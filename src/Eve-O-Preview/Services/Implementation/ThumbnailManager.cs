//Eve-O Preview Plus is a program designed to deliver quality of life tooling. Primarily but not limited to enabling rapid window foreground and focus changes for the online game Eve Online.
//Copyright (C) 2026  Aura Asuna
//
//This program is free software: you can redistribute it and/or modify
//it under the terms of the GNU General Public License as published by
//the Free Software Foundation, either version 3 of the License, or
//(at your option) any later version.
//
//This program is distributed in the hope that it will be useful,
//but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//GNU General Public License for more details.
//
//You should have received a copy of the GNU General Public License
//along with this program.  If not, see <https://www.gnu.org/licenses/>.

using EveOPreview.Configuration;
using EveOPreview.Configuration.Implementation;
using EveOPreview.Mediator.Messages;
using EveOPreview.Mediator.Messages.Process;
using EveOPreview.Services.Interface;
using EveOPreview.Services.Implementation;
using EveOPreview.View;
using MediatR;
using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Threading;
using EveOPreview.UI;

namespace EveOPreview.Services
{
    sealed partial class ThumbnailManager : IThumbnailManager, IDisposable
    {
        #region Private constants
        private const int WINDOW_POSITION_THRESHOLD_LOW = -10_000;
        private const int WINDOW_POSITION_THRESHOLD_HIGH = 31_000;
        private const int WINDOW_SIZE_THRESHOLD = 10;
        private const int FORCED_REFRESH_CYCLE_THRESHOLD = 2;
        private const int DEFAULT_LOCATION_CHANGE_NOTIFICATION_DELAY = 2;

        private const string DEFAULT_CLIENT_TITLE = "EVE";
        #endregion

        #region Private fields
        private readonly IMediator _mediator;
        private readonly IProcessMonitor _processMonitor;
        private readonly CharacterIdentityCache _identities;
        private readonly IWindowManager _windowManager;
        private readonly IThumbnailConfiguration _configuration;
        private readonly DispatcherTimer _thumbnailUpdateTimer;
        private readonly IThumbnailViewFactory _thumbnailViewFactory;
        private readonly Dictionary<IntPtr, IThumbnailView> _thumbnailViews;
        // Oldest activation first; the most recently active preview is raised last.
        private readonly List<IntPtr> _thumbnailActivationOrder = new List<IntPtr>();
        private bool _refreshThumbnailZOrder;
        private bool _wasAlwaysOnTop;
        private IntPtr _lastForegroundWindowHandle;
        private readonly IHotkeyService _hotkeys;
        private readonly ApplicationPreferences _hotkeyPreferences;
        private readonly HunterMapController _hunterMap;
        private bool _diagnosticHotkeyPassthrough;
        private readonly IHookService _hookService;
        private readonly IGlobalEvents _globalEvents;
        private readonly ILogger _logger;

        private (IntPtr Handle, string Title) _activeClient;
        private IntPtr _externalApplication;

        private readonly object _locationChangeNotificationSyncRoot;
        private (IntPtr Handle, string Title, string ActiveClient, Point Location, int Delay) _enqueuedLocationChangeNotification;

        private bool _ignoreViewEvents;
        private bool _isHoverEffectActive;
        private IntPtr _hoveredThumbnailId;

        private int _refreshCycleCount;
        private int _hideThumbnailsDelay;
        private bool _compatibilityMode;
        private volatile bool _stopped;
        private bool _activationInProgress;
        private IThumbnailView _pendingMinimize;
        // UI thread only. A new selection may overtake several unconfirmed windows.
        private readonly HashSet<IntPtr> _supersededClients = new();
        private long _selectionRequested;
        // Two consecutive handoffs within the observed ~44 ms acceptance
        // window can leave an outgoing minimize on the next foreground queue
        // transition. Coalesce only automatic minimizes while repeats continue.
        internal const int RepeatWindowMs = 50;
        private long _lastMinimize;
        private readonly HashSet<IThumbnailView> _outgoing = new();
        private DispatcherTimer _minimizeTimer;
        private ForegroundWindowObserver _foregroundObserver;
        private bool _foregroundRefreshPending;
        private (IntPtr Active, IntPtr Predicted, IntPtr Previous) _affinityClients;
        #endregion

        public ThumbnailManager(IMediator mediator, IThumbnailConfiguration configuration, IProcessMonitor processMonitor, IWindowManager windowManager, IThumbnailViewFactory factory, IHotkeyService hotkeys, IHookService hookService, IGlobalEvents globalEvents, ILogger logger)
            : this(mediator, configuration, processMonitor, windowManager, factory, hotkeys, hookService, globalEvents, logger, null, null) { }

        public ThumbnailManager(IMediator mediator, IThumbnailConfiguration configuration, IProcessMonitor processMonitor, IWindowManager windowManager, IThumbnailViewFactory factory, IHotkeyService hotkeys, IHookService hookService, IGlobalEvents globalEvents, ILogger logger,
            Logs.CombatLogService combatLogs, ApplicationPreferences preferences)
            : this(mediator, configuration, processMonitor, windowManager, factory, hotkeys, hookService, globalEvents, logger, combatLogs, preferences, null) { }

        public ThumbnailManager(IMediator mediator, IThumbnailConfiguration configuration, IProcessMonitor processMonitor, IWindowManager windowManager, IThumbnailViewFactory factory, IHotkeyService hotkeys, IHookService hookService, IGlobalEvents globalEvents, ILogger logger,
            Logs.CombatLogService combatLogs = null, ApplicationPreferences preferences = null, CharacterIdentityCache identities = null,
            Esi.EsiPreviewLookup previewLookup = null, HunterMapController hunterMap = null)
        {
            this._mediator = mediator;
            _hunterMap = hunterMap;
            this._processMonitor = processMonitor;
            _identities = identities;
            this._windowManager = windowManager;
            this._configuration = configuration;
            _appliedThumbnailSize = configuration.ThumbnailSize;
            this._thumbnailViewFactory = factory;
            this._hotkeys = hotkeys;
            _hotkeyPreferences = preferences;
            _diagnosticHotkeyPassthrough = preferences?.DiagnosticHotkeyPassthrough ?? false;
            if (preferences != null) preferences.Changed += HotkeyPreferencesChanged;
            _hookService = hookService;
            _globalEvents = globalEvents;
            _logger = logger;
            InitializeCombatLogs(combatLogs, preferences, previewLookup);

            _logger.Verbose("ThumbnailManager: Constructor initializing. RefreshPeriod={RefreshPeriod}ms, ThumbnailSize={Width}x{Height}", 
                configuration.ThumbnailRefreshPeriod, configuration.ThumbnailSize.Width, configuration.ThumbnailSize.Height);

            this._activeClient = (IntPtr.Zero, ThumbnailManager.DEFAULT_CLIENT_TITLE);

            this.EnableViewEvents();
            this._isHoverEffectActive = false;

            this._refreshCycleCount = 0;
            this._locationChangeNotificationSyncRoot = new object();
            this._enqueuedLocationChangeNotification = (IntPtr.Zero, null, null, Point.Empty, -1);

            this._thumbnailViews = new Dictionary<IntPtr, IThumbnailView>();

            //  DispatcherTimer setup
            this._thumbnailUpdateTimer = new DispatcherTimer();
            this._thumbnailUpdateTimer.Tick += ThumbnailUpdateTimerTick;
            this._thumbnailUpdateTimer.Interval = new TimeSpan(0, 0, 0, 0, configuration.ThumbnailRefreshPeriod);

            this._hideThumbnailsDelay = this._configuration.HideThumbnailsDelay;

            this._globalEvents.CurrentProfileChanged += HandleCurrentProfileChanged;
            this._globalEvents.HotkeysChanged += RegisterAllHotkeys;
            _compatibilityMode = configuration.EnableCompatibilityMode;

            RegisterAllHotkeys();
            
            _logger.Verbose("ThumbnailManager: Constructor completed");
        }

        private void HandleCurrentProfileChanged(SelectedProfileChangedNotification obj)
        {
            _windowManager.CancelPendingFocus();
            CancelPendingSelection();
            if (_stopped) return;
            _logger.Verbose("ThumbnailManager: Profile changed, re-registering hotkeys");
            RegisterAllHotkeys();
            ApplyRuntimeSettings();
        }

        public void ApplyRuntimeSettings()
        {
            if (_stopped) return;
            InvalidateThumbnailUndo();
            ClearThumbnailSelection();
            _thumbnailUpdateTimer.Interval = TimeSpan.FromMilliseconds(_configuration.ThumbnailRefreshPeriod);
            _hideThumbnailsDelay = _configuration.HideThumbnailsDelay;
            _enqueuedLocationChangeNotification = (IntPtr.Zero, null, null, Point.Empty, -1);
            _isHoverEffectActive = false;
            _hoveredThumbnailId = IntPtr.Zero;
            // A renderer change requires new views; ordinary profile changes preserve DWM.
            foreach (var title in _configuration.PerClientThumbnailSizes.Keys.ToArray())
                _configuration.PerClientThumbnailSizes[title] = ScaleSize(_configuration.PerClientThumbnailSizes[title], 1);
            if (_compatibilityMode != _configuration.EnableCompatibilityMode)
            {
                _windowManager.CancelPendingFocus();
                CancelPendingSelection();
                var preservedLocations = _thumbnailViews.Values.Where(PreserveLoggedOutThumbnailPosition)
                    .ToDictionary(view => view.Id, view => { view.ZoomOut(); return view.ThumbnailLocation; });
                foreach (var view in _thumbnailViews.Values) view.Close();
                _thumbnailViews.Clear();
                _thumbnailActivationOrder.Clear();
                _compatibilityMode = _configuration.EnableCompatibilityMode;
                foreach (var process in _processMonitor.GetAllProcesses())
                {
                    var view = AddThumbnail(process);
                    if (preservedLocations.TryGetValue(view.Id, out var location)) view.ThumbnailLocation = location;
                }
            }
            bool wasIgnoring = _ignoreViewEvents;
            _ignoreViewEvents = true;
            try
            {
                foreach (var view in _thumbnailViews.Values)
                {
                    view.CancelInteraction();
                    view.ZoomOut();
                    view.SetSizeLimitations(_configuration.ThumbnailMinimumSize, _configuration.ThumbnailMaximumSize);
                    if (!IsManageableThumbnail(view) && !PreserveLoggedOutThumbnailPosition(view))
                        view.ThumbnailLocation = _configuration.LoginThumbnailLocation;
                }
            }
            finally { _ignoreViewEvents = wasIgnoring; }
            UpdateThumbnailFrames();
            ApplyRegionLayout();
            _appliedThumbnailSize = _configuration.ThumbnailSize;
            UpdateThumbnailTitleFont();
            _refreshThumbnailZOrder = true;
            RefreshPreviewTargets();
            RefreshThumbnails();
        }

        public void ApplyLogoutThumbnailPositionSetting()
        {
            if (_stopped || _configuration.GetThumbnailRegion(DEFAULT_CLIENT_TITLE) != null) return;
            bool wasIgnoring = _ignoreViewEvents;
            _ignoreViewEvents = true;
            try
            {
                foreach (var view in _thumbnailViews.Values.Where(IsLoggedOutThumbnail))
                {
                    if (_selectionOrigins.ContainsKey(view)) CancelSelectionTransform();
                    if (view.IsInteracting) view.CancelInteraction();
                    // Position edits from the previous policy can refer to a different saved layout.
                    if (_thumbnailUndo is { } undo && undo.Before.Views.TryGetValue(view, out var before)
                        && before.Location != undo.After.Views[view].Location)
                        _thumbnailUndo = null;
                    if (_configuration.PreserveThumbnailPositionOnLogout) continue;
                    view.ZoomOut();
                    view.ThumbnailLocation = GetLoginThumbnailLocation(_activeClient.Title);
                    view.SetGroupInteraction(false);
                    view.Refresh(false);
                }
            }
            finally { _ignoreViewEvents = wasIgnoring; }
        }

        public IThumbnailView GetClientByTitle(string title)
        {
            _logger.Verbose("ThumbnailManager.GetClientByTitle: Looking up client by title: {Title}", title);
            title = EveClientTitle.Normalize(title);
            var result = _thumbnailViews.FirstOrDefault(x => x.Value.Title == title).Value;
            _logger.Verbose("ThumbnailManager.GetClientByTitle: Found: {Result}", result != null ? "Yes" : "No");
            return result;
        }

        public IThumbnailView GetClientByPointer(IntPtr ptr)
        {
            _logger.Verbose("ThumbnailManager.GetClientByPointer: Looking up client by handle 0x{Handle:X}", ptr);
            var result = _thumbnailViews.FirstOrDefault(x => x.Key == ptr).Value;
            _logger.Verbose("ThumbnailManager.GetClientByPointer: Found: {Result}", result != null ? "Yes" : "No");
            return result;
        }

        public IThumbnailView GetActiveClient()
        {
            var result = GetClientByPointer(this._activeClient.Handle);
            _logger.Verbose("ThumbnailManager.GetActiveClient: Active client handle 0x{Handle:X}, Result: {Result}", this._activeClient.Handle, result?.Title ?? "(null)");
            return result;
        }

        public Dictionary<IntPtr, IThumbnailView> GetAllKnownClients()
        {
            _logger.Verbose("ThumbnailManager.GetAllKnownClients: Returning {Count} known clients", _thumbnailViews.Count);
            return new Dictionary<IntPtr, IThumbnailView>(_thumbnailViews);
        }

        public void SetActive(KeyValuePair<IntPtr, IThumbnailView> newClient)
        {
            string clientTitle = newClient.Value?.Title ?? "(NULL)";
            _logger.Verbose("ThumbnailManager.SetActive: Setting active client to {ClientTitle} (Handle: 0x{Handle:X})", clientTitle, newClient.Key);

            if (newClient.Value == null)
            {
                _logger.Warning("ThumbnailManager.SetActive: Cannot activate null client");
                return;
            }

            using var selection = ActivationTrace.Enter("Select", newClient.Key);
            IThumbnailView previousActiveClient = this.GetActiveClient();
            // Only in-memory selection bookkeeping precedes the focus request.
            // Painting, composition, z-order, layouts and affinity must not delay it.
            if (previousActiveClient != null) _supersededClients.Add(previousActiveClient.Id);
            _selectionRequested = Stopwatch.GetTimestamp();
            _minimizeTimer?.Stop();
            this.SwitchActiveClient(newClient.Key, newClient.Value.Title, minimizePrevious: false);
            this._windowManager.ActivateWindow(newClient.Key);
            ApplyActiveClientAppearance(newClient.Value, previousActiveClient);
        }

        private void ApplyActiveClientAppearance(IThumbnailView selected, IThumbnailView previousActiveClient)
        {
            // Submit the two selection frames before any layout/z-order maintenance.
            if (previousActiveClient != null && previousActiveClient != selected) previousActiveClient.ClearBorder();
            selected.SetHighlight(_configuration.EnableActiveClientHighlight, _configuration.ActiveClientHighlightThickness);
            selected.RefreshAppearance();
            ActivationTrace.Current?.Record("Highlight", selected.Id, _configuration.EnableActiveClientHighlight ? 1 : 0);
            _logger.Verbose("ThumbnailManager: Active outline submitted for 0x{Handle:X}", selected.Id);
            this.RaiseActivatedThumbnail(selected);
            bool wasIgnoring = _ignoreViewEvents;
            _ignoreViewEvents = true;
            try
            {
                foreach (var view in _thumbnailViews.Values)
                {
                    if (!_isHoverEffectActive && IsManageableThumbnail(view))
                        view.ThumbnailLocation = _configuration.GetThumbnailLocation(view.Title, selected.Title, view.ThumbnailLocation);
                    if (_configuration.HideActiveClientThumbnail && view.Id == selected.Id) view.Hide();
                    else if (_configuration.HideActiveClientThumbnail && view == previousActiveClient &&
                        !_configuration.IsThumbnailDisabled(view.Title)) view.Show();
                    view.RefreshAppearance();
                }
            }
            finally { _ignoreViewEvents = wasIgnoring; }

            this._refreshThumbnailZOrder = true;
            // Foreground acquisition can still be pending or denied. Never
            // minimize the window that still has focus to force the handoff.
            if (!_configuration.MinimizeInactiveClients) _pendingMinimize = null;
            else
            {
                _pendingMinimize ??= previousActiveClient;
                if (_pendingMinimize == selected) _pendingMinimize = null;
            }
            if (_selectionRequested != 0 || _pendingMinimize != null)
                ConfirmClientForeground(_windowManager.GetForegroundWindowHandle());
        }

        private void CancelPendingSelection(bool discardOutgoing = true)
        {
            if (discardOutgoing)
            {
                _outgoing.Clear();
                _lastMinimize = 0;
                _minimizeTimer?.Stop();
            }
            _selectionRequested = 0;
            _supersededClients.Clear();
            _pendingMinimize = null;
        }

        // Both WinEvent and polling can see A or B during A -> B -> C. Neither
        // observation is a new selection. Leave MRU, borders, prediction and the
        // outgoing source alone. Never issue focus from an observation. A denied
        // handoff must eventually let the real foreground become authoritative.
        private bool AcceptForeground(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return false;
            if (handle == _activeClient.Handle) return true;
            if (_selectionRequested == 0)
            {
                if (_outgoing.Count != 0 && !_thumbnailViews.ContainsKey(handle)) CancelPendingSelection();
                return true;
            }
            if (_supersededClients.Contains(handle) &&
                Stopwatch.GetElapsedTime(_selectionRequested).TotalMilliseconds < ClientWindowTransitions.TimeoutMs)
            {
                ActivationTrace.Current?.Record("Superseded", handle);
                return false;
            }
            _windowManager.CancelPendingFocus();
            if (!_thumbnailViews.ContainsKey(handle)) CancelPendingSelection();
            else
            {
                _selectionRequested = 0;
                _supersededClients.Clear();
            }
            return true;
        }

        internal void ConfirmClientForeground(IntPtr foreground)
        {
            if (foreground == 0 || foreground != _activeClient.Handle) return;
            if (_selectionRequested == 0 && _pendingMinimize == null) return;
            var previous = _pendingMinimize;
            CancelPendingSelection(discardOutgoing: false);
            if (previous != null && CanMinimize(previous))
            {
                bool repeating = _lastMinimize != 0 && Stopwatch.GetElapsedTime(_lastMinimize).TotalMilliseconds < RepeatWindowMs;
                _lastMinimize = Stopwatch.GetTimestamp();
                if (!repeating && _outgoing.Count == 0)
                {
                    _windowManager.MinimizeWindow(previous.Id, false);
                    return;
                }
                _outgoing.Add(previous);
            }
            if (_outgoing.Count == 0) return;
            if (_minimizeTimer == null)
            {
                _minimizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RepeatWindowMs) };
                _minimizeTimer.Tick += (_, _) => FlushOutgoing();
            }
            _minimizeTimer.Stop();
            _minimizeTimer.Start();
        }

        private bool CanMinimize(IThumbnailView view) =>
            !_stopped && _configuration.MinimizeInactiveClients && view.Id != _activeClient.Handle &&
            _thumbnailViews.GetValueOrDefault(view.Id) == view && !_configuration.IsPriorityClient(view.Title);

        private void FlushOutgoing()
        {
            _minimizeTimer?.Stop();
            if (_selectionRequested != 0) return;
            foreach (var view in _outgoing)
            {
                if (_windowManager.GetForegroundWindowHandle() != _activeClient.Handle) break;
                if (CanMinimize(view)) _windowManager.MinimizeWindow(view.Id, false);
            }
            _outgoing.Clear();
        }

        private void ForegroundWindowChanged(IntPtr handle)
        {
            ActivationTrace.Current?.Record("Observed", handle);
            if (_stopped || _foregroundRefreshPending ||
                (_selectionRequested == 0 && _outgoing.Count == 0 && !_thumbnailViews.ContainsKey(handle))) return;
            // WinEvent callbacks can reenter during native activation. Coalesce them
            // into the UI queue and read the latest foreground after native dispatch;
            // rejecting a mismatched event HWND here can lose the final transition.
            _foregroundRefreshPending = true;
            // Send priority uses foreground dispatcher processing. WPF treats Input
            // priority as background processing, which can starve under continuous input.
            Dispatcher.UIThread.Post(ReconcileForegroundWindow, DispatcherPriority.Send);
        }

        private void ReconcileForegroundWindow()
        {
            _foregroundRefreshPending = false;
            if (_stopped || _activationInProgress) return;
            var handle = _windowManager.GetForegroundWindowHandle();
            ActivationTrace.Current?.Record("Reconcile", handle, _activeClient.Handle);
            if (!AcceptForeground(handle)) return;
            ConfirmClientForeground(handle);
            if (handle == _activeClient.Handle || !_thumbnailViews.TryGetValue(handle, out var selected)) return;
            _activationInProgress = true;
            try
            {
                var previous = GetActiveClient();
                SwitchActiveClient(handle, selected.Title, minimizePrevious: false);
                ApplyActiveClientAppearance(selected, previous);
                UpdateActivationAffinity(handle, IntPtr.Zero, previous?.Id ?? IntPtr.Zero);
            }
            catch (Exception ex) { _logger.Error(ex, "Reconciling foreground-client appearance failed"); }
            finally { _activationInProgress = false; }
        }

        public void CycleNextClient(bool isForwards, SortedDictionary<int, string> cycleOrder)
        {
            if (_activationInProgress || _stopped) return;
            ActivationTrace.Current?.Record("Cycle", _activeClient.Handle, isForwards ? 1 : -1);
            string activeClientTitle = _activeClient.Title ?? "(LOGIN SCREEN)";
            _logger.Verbose("ThumbnailManager.CycleNextClient: Cycling clients. Direction={Direction}, ActiveClient={ActiveClient}", isForwards ? "Forward" : "Backward", activeClientTitle);

            string nextClientTitle = FindNextClientInCycleGroup(isForwards, activeClientTitle, cycleOrder);
            string nextNextClientTitle = FindNextClientInCycleGroup(isForwards, nextClientTitle, cycleOrder);

            _logger.Verbose("ThumbnailManager.CycleNextClient: Next={NextClient}, NextNext={NextNextClient}", nextClientTitle, nextNextClientTitle);

            KeyValuePair<IntPtr, IThumbnailView> nextClient = _thumbnailViews.FirstOrDefault(x => x.Value.Title == nextClientTitle);
            KeyValuePair<IntPtr, IThumbnailView> nextNextClient = _thumbnailViews.FirstOrDefault(x => x.Value.Title == nextNextClientTitle);

            if (nextClient.Value != null)
            {
                _logger.Verbose("ThumbnailManager.CycleNextClient: Updating CPU affinity. Active=0x{Active:X}, Next=0x{Next:X}, Prev=0x{Prev:X}",
                    _activeClient.Handle, nextClient.Key, IntPtr.Zero);
                ActivateClient(nextClient.Value, nextNextClient.Key == nextClient.Key ? IntPtr.Zero : nextNextClient.Key,
                    _activeClient.Handle, saveLayouts: false);
            }
            
            _logger.Verbose("ThumbnailManager.CycleNextClient: Cycle completed");
        }

        public void CycleLoginClients()
        {
            if (_activationInProgress || _stopped) return;
            var clients = OrderLoginClients(_processMonitor.GetAllProcesses(), p => _identities?.GetProcessUserId(p))
                .Where(p => _thumbnailViews.ContainsKey(p.MainWindowHandle)).ToArray();
            if (clients.Length == 0) return;
            int current = Array.FindIndex(clients, p => p.MainWindowHandle == _activeClient.Handle);
            var next = clients[(current + 1) % clients.Length];
            var predicted = clients[(current + 2) % clients.Length];
            ActivateClient(_thumbnailViews[next.MainWindowHandle], clients.Length > 1 ? predicted.MainWindowHandle : IntPtr.Zero,
                _activeClient.Handle, saveLayouts: false);
        }

        internal static IProcessInfo[] OrderLoginClients(IEnumerable<IProcessInfo> processes, Func<IProcessInfo, long?> userId) =>
            processes.Where(p => p.IsLoginClient).OrderBy(p => userId(p) ?? p.ProcessId).ThenBy(p => p.ProcessId).ToArray();

        private string FindNextClientInCycleGroup(bool isForwards, string findThisTitleFirst, SortedDictionary<int, string> cycleOrder)
        {
            // Keep the active character's position even when it has just been skipped.
            // Both selection and next-client prediction walk the same eligible sequence.
            var orderedTitles = (isForwards ? cycleOrder.Values : cycleOrder.Values.Reverse()).ToArray();
            int start = Array.IndexOf(orderedTitles, findThisTitleFirst);
            for (int step = 1; step <= orderedTitles.Length; step++)
            {
                string title = orderedTitles[(start + step) % orderedTitles.Length];
                if (!_configuration.IsClientCycleSkipped(title) && _thumbnailViews.Any(tv => tv.Value.Title == title)) return title;
            }
            return null;
        }

    public string HotkeyRegistrationWarning => _hotkeys.RegistrationWarning;
    public IReadOnlyList<FormattableString> HotkeyRegistrationWarnings => _hotkeys.RegistrationWarnings;

        public void RegisterAllHotkeys()
        {
            if (_stopped) return;
            // Read the incoming profile on every replacement, including RefreshHotkeys during load.
            if (_configuration.UseWindowsHotkeys && _diagnosticHotkeyPassthrough)
            {
                _diagnosticHotkeyPassthrough = false;
                _hotkeyPreferences?.SetDiagnosticHotkeyPassthrough(false);
            }
            var bindings = new List<HotkeyBinding>();
            // Editing overlays never take focus, so Escape must work globally.
            // The temporary binding takes precedence over configured shortcuts.
            if (_cancelRegionEdit != null) bindings.Add(new("Escape", () => _cancelRegionEdit?.Invoke()));
            bool onRelease = !_configuration.UseWindowsHotkeys && _configuration.GlobalHotkeysOnRelease;
            foreach (var group in _configuration.CycleGroups)
            {
                // A stable snapshot survives UI edits until Replace invalidates queued actions.
                var order = new SortedDictionary<int, string>(group.ClientsOrder);
                bool includeLoginClients = group.IncludeLoginClients;
                foreach (var key in group.ForwardHotkeys)
                    bindings.Add(new(key, () => CycleGroupClients(true, order, includeLoginClients), onRelease));
                foreach (var key in group.BackwardHotkeys)
                    bindings.Add(new(key, () => CycleGroupClients(false, order, includeLoginClients), onRelease));
            }
            bindings.Add(new(_configuration.ToggleHideActiveClientsHotkey,
                () => _ = _mediator.Send(new ThumbnailToggleHideAll()), onRelease));
            bindings.Add(new(_configuration.MinimizeAllClientsHotkey,
                () => _ = _mediator.Send(new MinimizeAllClients()), onRelease));
            bindings.Add(new(_configuration.CycleLoginClientsHotkey, CycleLoginClients, onRelease));
            _hotkeys.Replace(bindings, _configuration.UseWindowsHotkeys ? HotkeyMode.OperatingSystem : HotkeyMode.Global, _diagnosticHotkeyPassthrough);
        }

        private void HotkeyPreferencesChanged()
        {
            if (_hotkeyPreferences.Theme == "Legacy")
            {
                InvalidateThumbnailUndo();
                ClearThumbnailSelection();
                foreach (var view in _thumbnailViews.Values) view.CancelInteraction();
            }
            bool passthrough = _hotkeyPreferences.DiagnosticHotkeyPassthrough;
            if (_diagnosticHotkeyPassthrough == passthrough) return;
            _diagnosticHotkeyPassthrough = passthrough;
            RegisterAllHotkeys();
        }

        private void UnregisterExistingHotkeys() => _hotkeys.Replace(Array.Empty<HotkeyBinding>(),
            _configuration.UseWindowsHotkeys ? HotkeyMode.OperatingSystem : HotkeyMode.Global);

        public void Start()
        {
            _stopTask = null;
            _stopped = false;
            _combatLogs?.Start();
            RefreshPreviewTargets();
            if (_foregroundObserver == null)
            {
                try { _foregroundObserver = new ForegroundWindowObserver(ForegroundWindowChanged, _logger); }
                catch (System.ComponentModel.Win32Exception ex)
                { _logger.Warning(ex, "Foreground notifications unavailable; thumbnail polling remains enabled"); }
            }
            RegisterAllHotkeys();
            _logger.Verbose("ThumbnailManager.Start: Starting thumbnail manager. RefreshPeriod={RefreshPeriod}ms", this._configuration.ThumbnailRefreshPeriod);
            this._thumbnailUpdateTimer.Start();

            this.RefreshThumbnails();
            _logger.Verbose("ThumbnailManager.Start: Service started successfully");
        }

        private Task _stopTask;

        public void Stop() => _ = StopAsync(sessionEnding: false);

        public Task StopAsync(bool sessionEnding)
        {
            // Dispose can follow a timed-out Windows session callback. Do not issue
            // a second unregister or wait again for its already-running input work.
            if (_stopTask is not null) return _stopTask;
            _logger.Verbose("ThumbnailManager.Stop: Stopping thumbnail manager");
            this._thumbnailUpdateTimer.Stop();
            InvalidateThumbnailUndo();
            ClearThumbnailSelection();
            _stopped = true;
            RefreshPreviewTargets();
            CancelPendingSelection();
            if (_windowManager is WindowManager windows) windows.ResetTransitions();
            _cancelRegionEdit?.Invoke();
            _cancelRegionEdit = null;
            _combatLogs?.Stop();
            ApplyCombatOverlays();
            _foregroundObserver?.Dispose();
            _foregroundObserver = null;
            if (sessionEnding)
                return _stopTask = Task.Run(UnregisterExistingHotkeys);

            UnregisterExistingHotkeys();
            _logger.Verbose("ThumbnailManager.Stop: Service stopped");
            return _stopTask = Task.CompletedTask;
        }

        public void Dispose()
        {
            Stop();
            DisposeCombatLogs();
            if (_hotkeyPreferences != null) _hotkeyPreferences.Changed -= HotkeyPreferencesChanged;
            _globalEvents.CurrentProfileChanged -= HandleCurrentProfileChanged;
            _globalEvents.HotkeysChanged -= RegisterAllHotkeys;
            _thumbnailUpdateTimer.Tick -= ThumbnailUpdateTimerTick;
            foreach (var view in _thumbnailViews.Values) view.Close();
            _thumbnailViews.Clear();
        }

        private void ThumbnailUpdateTimerTick(object sender, EventArgs e)
        {
            _logger.Verbose("ThumbnailManager.ThumbnailUpdateTimerTick: Timer tick - updating thumbnails list and refreshing");
            this.UpdateThumbnailsList();
            this.RefreshThumbnails();
            // Admit new clients and apply refreshed topology while retaining the
            // predicted/previous roles. The service skips unchanged assignments.
            if (!_stopped && _configuration.EnableAutomaticCpuAffinity)
                UpdateActivationAffinity(_affinityClients.Active, _affinityClients.Predicted, _affinityClients.Previous);
        }

        private async void UpdateThumbnailsList()
        {
            _logger.Verbose("ThumbnailManager.UpdateThumbnailsList: Updating thumbnails list");
            this._processMonitor.GetUpdatedProcesses(out ICollection<IProcessInfo> addedProcesses, out ICollection<IProcessInfo> updatedProcesses, out ICollection<IProcessInfo> removedProcesses);

            List<string> viewsAdded = new List<string>();
            List<string> viewsRemoved = new List<string>();
            bool loginLayoutChanged = CaptureEnteringLogin(updatedProcesses);

            _logger.Verbose("ThumbnailManager.UpdateThumbnailsList: Processing changes. Added={AddedCount}, Updated={UpdatedCount}, Removed={RemovedCount}",
                addedProcesses?.Count ?? 0, updatedProcesses?.Count ?? 0, removedProcesses?.Count ?? 0);

            foreach (IProcessInfo process in removedProcesses)
            {
                if (_windowManager is WindowManager windows) windows.ForgetClient(process.MainWindowHandle);
                _hookService.ForgetClient(process);
                IThumbnailView view = this._thumbnailViews[process.MainWindowHandle];
                _supersededClients.Remove(view.Id);
                _outgoing.Remove(view);
                if (_pendingMinimize == view) _pendingMinimize = null;
                if (_activeClient.Handle == view.Id) CancelPendingSelection();

                _logger.Verbose("ThumbnailManager.UpdateThumbnailsList: Removing thumbnail view: {Title} (Handle: 0x{Handle:X})", view.Title, view.Id);
                // Closing a hovered source need not deliver pointer-leave. Release its
                // hover before detaching callbacks so saved layouts can resume updating.
                ThumbnailViewLostFocus(view.Id);
                ForgetThumbnailUndo(view);
                RemoveThumbnailSelection(view.Id);
                if (process.HasEnteredCharacterSession && process.WindowSession is { } session)
                {
                    view.CancelInteraction();
                    view.ZoomOut();
                    session.DetachedThumbnailLocation = view.ThumbnailLocation;
                }
                this._thumbnailViews.Remove(view.Id);
                this._thumbnailActivationOrder.Remove(view.Id);
                if (view.Title != ThumbnailManager.DEFAULT_CLIENT_TITLE)
                {
                    viewsRemoved.Add(view.Title);
                }

                view.ThumbnailResized = null;
                view.ThumbnailMoved = null;
                view.ThumbnailFocused = null;
                view.ThumbnailLostFocus = null;
                view.ThumbnailActivated = null;
                view.ThumbnailDeactivated = null;

                view.Close();
                if (_activeClient.Handle == process.MainWindowHandle) _activeClient = (IntPtr.Zero, DEFAULT_CLIENT_TITLE);
            }


            foreach (IProcessInfo process in addedProcesses)
            {
                IThumbnailView view = AddThumbnail(process);

                if (view.Title != ThumbnailManager.DEFAULT_CLIENT_TITLE)
                {
                    viewsAdded.Add(view.Title);
                }

                if (process.IsEveClient) _ = _hookService.TryInstallHooksAsync(process);
            }

            foreach (IProcessInfo process in updatedProcesses)
            {
                this._thumbnailViews.TryGetValue(process.MainWindowHandle, out IThumbnailView view);

                if (view == null)
                {
                    _logger.Warning("ThumbnailManager.UpdateThumbnailsList: Updated process {Title} (PID={PID}) has no corresponding thumbnail view", process.Title, process.ProcessId);
                    continue;
                }

                if (process.PreviewTitle != view.Title)
                {
                    _logger.Verbose("ThumbnailManager.UpdateThumbnailsList: Thumbnail title changed: {OldTitle} -> {NewTitle}", view.Title, process.Title);
                    viewsRemoved.Add(view.Title);
                    ForgetThumbnailUndo(view);
                    RemoveThumbnailSelection(view.Id);
                    view.CancelInteraction();
                    view.ZoomOut();
                    bool wasDocked = _configuration.GetThumbnailRegion(view.Title) != null;
                    view.Title = process.PreviewTitle;
                    if (_activeClient.Handle == process.MainWindowHandle) _activeClient.Title = view.Title;
                    view.SetFrames(_configuration.ShowThumbnailFrames && _configuration.GetThumbnailRegion(view.Title) == null);
                    if (process.IsLoginClient && process.HasEnteredCharacterSession)
                    {
                        if (!PreserveLoggedOutThumbnailPosition(view))
                            view.ThumbnailLocation = GetLoginThumbnailLocation(_activeClient.Title);
                    }
                    else if (wasDocked || _configuration.GetThumbnailRegion(view.Title) != null)
                        view.ThumbnailLocation = _configuration.GetThumbnailLocation(view.Title, _activeClient.Title, _configuration.LoginThumbnailLocation);
                    view.ThumbnailSize = _configuration.GetThumbnailSize(view.Title);
                    viewsAdded.Add(view.Title);

                    this.ApplyClientLayout(view.Id, view.Title);
                    ApplyCombatOverlay(view);
                }
            }

            if (viewsAdded.Count > 0 || viewsRemoved.Count > 0) RefreshPreviewTargets();
            if (loginLayoutChanged) await SaveLayoutChanges();
            if ((viewsAdded.Count > 0) || (viewsRemoved.Count > 0))
            {
                _logger.Verbose("ThumbnailManager.UpdateThumbnailsList: Publishing thumbnail list update. Added={AddedCount}, Removed={RemovedCount}", 
                    viewsAdded.Count, viewsRemoved.Count);
                await this._mediator.Publish(new ThumbnailListUpdated(viewsAdded, viewsRemoved));
            }
        }

        private IThumbnailView AddThumbnail(IProcessInfo process)
        {
            string title = process.PreviewTitle;
            IThumbnailView view = _thumbnailViewFactory.Create(process.MainWindowHandle, title, _configuration.GetThumbnailSize(title));
            view.TitleFontSettings = _configuration.TitleFontSettings;
            view.IsOverlayEnabled = _configuration.ShowThumbnailOverlays;
            view.SetFrames(_configuration.ShowThumbnailFrames && _configuration.GetThumbnailRegion(view.Title) == null);
            view.SetSizeLimitations(_configuration.ThumbnailMinimumSize, _configuration.ThumbnailMaximumSize);
            view.ThumbnailSize = _configuration.GetThumbnailSize(view.Title);
            view.SetTopMost(_configuration.ShowThumbnailsAlwaysOnTop);
            if (process.IsLoginClient && process.HasEnteredCharacterSession)
            {
                var detached = process.WindowSession?.DetachedThumbnailLocation;
                view.ThumbnailLocation = detached.HasValue && PreserveLoggedOutThumbnailPosition(view)
                    ? detached.Value : GetLoginThumbnailLocation(_activeClient.Title);
            }
            else
                view.ThumbnailLocation = IsManageableThumbnail(view) || _configuration.GetThumbnailRegion(view.Title) != null
                    ? _configuration.GetThumbnailLocation(view.Title, _activeClient.Title, view.ThumbnailLocation)
                    : _configuration.LoginThumbnailLocation;
            if (process.WindowSession != null) process.WindowSession.DetachedThumbnailLocation = null;
            _thumbnailViews.Add(view.Id, view);
            _thumbnailActivationOrder.Insert(0, view.Id);
            view.ThumbnailResized = ThumbnailViewResized;
            view.ThumbnailMoved = ThumbnailViewMoved;
            view.ThumbnailFocused = ThumbnailViewFocused;
            view.ThumbnailLostFocus = ThumbnailViewLostFocus;
            view.ThumbnailActivated = ThumbnailActivated;
            view.ThumbnailDeactivated = ThumbnailDeactivated;
            ApplyClientLayout(view.Id, view.Title);
            ApplyCombatOverlay(view);
            return view;
        }

        private void RefreshThumbnails()
        {
            _logger.Verbose("ThumbnailManager.RefreshThumbnails: Starting refresh cycle. CurrentCount={RefreshCount}, ThumbnailCount={ThumbnailCount}", 
                this._refreshCycleCount, this._thumbnailViews.Count);
            
            IntPtr foregroundWindowHandle = this._windowManager.GetForegroundWindowHandle();
            ActivationTrace.Current?.Record("Poll", foregroundWindowHandle, _activeClient.Handle);

            // The foreground window can be NULL in certain circumstances, such as when a window is losing activation.
            // It is safer to just skip this refresh round than to do something while the system state is undefined
            if (foregroundWindowHandle == IntPtr.Zero)
            {
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Foreground window is null, skipping refresh");
                return;
            }

            _logger.Verbose("ThumbnailManager.RefreshThumbnails: Foreground window handle: 0x{Handle:X}", foregroundWindowHandle);

            string foregroundWindowTitle = null;

            // Check if the foreground window handle is one of the known handles for client windows or their thumbnails
            bool isClientWindow = this.IsClientWindowActive(foregroundWindowHandle);
            bool isMainWindowActive = this.IsMainWindowActive(foregroundWindowHandle);

            if ((foregroundWindowHandle != this._lastForegroundWindowHandle && (isClientWindow || isMainWindowActive))
                || this._wasAlwaysOnTop != this._configuration.ShowThumbnailsAlwaysOnTop)
            {
                this._refreshThumbnailZOrder = true;
            }
            this._lastForegroundWindowHandle = foregroundWindowHandle;
            this._wasAlwaysOnTop = this._configuration.ShowThumbnailsAlwaysOnTop;

            _logger.Verbose("ThumbnailManager.RefreshThumbnails: Window state - IsClientWindow={IsClient}, IsMainWindow={IsMain}", isClientWindow, isMainWindowActive);

            if (foregroundWindowHandle == this._activeClient.Handle)
            {
                foregroundWindowTitle = this._activeClient.Title;
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Active client window is foreground: {Title}", foregroundWindowTitle);
            }
            else if (this._thumbnailViews.TryGetValue(foregroundWindowHandle, out IThumbnailView foregroundView))
            {
                // This code will work only on Alt+Tab switch between clients
                foregroundWindowTitle = foregroundView.Title;
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Thumbnail window is foreground: {Title}", foregroundWindowTitle);
            }
            else if (!isClientWindow)
            {
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: External application activated: 0x{Handle:X}", foregroundWindowHandle);
                this._externalApplication = foregroundWindowHandle;
            }

            // No need to minimize EVE clients when switching out to non-EVE window (like thumbnail)
            if (AcceptForeground(foregroundWindowHandle) && !string.IsNullOrEmpty(foregroundWindowTitle))
            {
                var previousHandle = _activeClient.Handle;
                if (_pendingMinimize != null && previousHandle != foregroundWindowHandle)
                {
                    // The requested target never became foreground. Reconcile
                    // against the last confirmed client, not the failed target.
                    this.SwitchActiveClient(foregroundWindowHandle, foregroundWindowTitle, minimizePrevious: false);
                }
                else this.SwitchActiveClient(foregroundWindowHandle, foregroundWindowTitle);
                ConfirmClientForeground(foregroundWindowHandle);
                if (previousHandle != foregroundWindowHandle)
                    UpdateActivationAffinity(foregroundWindowHandle, IntPtr.Zero, previousHandle);
            }

            bool hideAllThumbnails = this._configuration.HideThumbnailsOnLostFocus && !(isClientWindow || isMainWindowActive);

            _logger.Verbose("ThumbnailManager.RefreshThumbnails: HideAllThumbnails={HideAll} (OnLostFocus={OnLostFocus})", hideAllThumbnails, this._configuration.HideThumbnailsOnLostFocus);

            // Wait for some time before hiding all previews
            if (hideAllThumbnails)
            {
                this._hideThumbnailsDelay--;
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Hide delay decremented to {Delay}", this._hideThumbnailsDelay);
                
                if (this._hideThumbnailsDelay > 0)
                {
                    hideAllThumbnails = false; // Postpone the 'hide all' operation
                    _logger.Verbose("ThumbnailManager.RefreshThumbnails: Postponing hide operation");
                }
                else
                {
                    this._hideThumbnailsDelay = 0; // Stop the counter
                    _logger.Verbose("ThumbnailManager.RefreshThumbnails: Hiding all thumbnails due to focus loss");
                }
            }
            else
            {
                this._hideThumbnailsDelay = this._configuration.HideThumbnailsDelay; // Reset the counter
            }

            this._refreshCycleCount++;

            bool forceRefresh;
            if (this._refreshCycleCount >= ThumbnailManager.FORCED_REFRESH_CYCLE_THRESHOLD)
            {
                this._refreshCycleCount = 0;
                forceRefresh = true;
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Force refresh triggered");
            }
            else
            {
                forceRefresh = false;
            }

            this.DisableViewEvents();

            // Geometry is resolved during the drag. Persist only after interaction ends;
            // a discovery tick must never pull a moving preview back to stored geometry.
            bool isInteracting = this._thumbnailViews.Values.Any(view => view.IsInteracting);
            if (!this._isHoverEffectActive && !isInteracting && this.TryDequeueLocationChange(out var locationChange))
            {
                _logger.Verbose("ThumbnailManager.RefreshThumbnails: Processing dequeued location change for {Title}", locationChange.Title);
                
                // The queued edit belongs to its original title even if the source logged out.
                this.RaiseThumbnailLocationUpdatedNotification(locationChange.Title);
            }

            // Hide, show, resize and move
            int visibleCount = 0;
            int hiddenCount = 0;
            
            foreach (KeyValuePair<IntPtr, IThumbnailView> entry in this._thumbnailViews)
            {
                IThumbnailView view = entry.Value;

                if (hideAllThumbnails || this._configuration.IsThumbnailDisabled(view.Title))
                {
                    if (view.IsActive)
                    {
                        _logger.Verbose("ThumbnailManager.RefreshThumbnails: Hiding {Title} (HideAll={HideAll}, Disabled={IsDisabled})", 
                            view.Title, hideAllThumbnails, this._configuration.IsThumbnailDisabled(view.Title));
                        view.Hide();
                        hiddenCount++;
                    }
                    continue;
                }

                if (this._configuration.HideActiveClientThumbnail && (view.Id == this._activeClient.Handle))
                {
                    if (view.IsActive)
                    {
                        _logger.Verbose("ThumbnailManager.RefreshThumbnails: Hiding active client thumbnail {Title}", view.Title);
                        view.Hide();
                        hiddenCount++;
                    }
                    continue;
                }

                // No need to update Thumbnails while one of them is highlighted
                if (!this._isHoverEffectActive && !view.IsInteracting)
                {
                    // Do not even move thumbnails with default caption
                    if (!PreserveLoggedOutThumbnailPosition(view) && (this.IsManageableThumbnail(view) || _configuration.GetThumbnailRegion(view.Title) != null))
                    {
                        view.ThumbnailLocation = this._configuration.GetThumbnailLocation(view.Title, this._activeClient.Title, view.ThumbnailLocation);
                    }

                    view.SetOpacity(this._configuration.ThumbnailOpacity);
                    view.SetTopMost(this._configuration.ShowThumbnailsAlwaysOnTop);
                }

                view.IsOverlayEnabled = this._configuration.ShowThumbnailOverlays;

                view.SetHighlight(
                    this._configuration.EnableActiveClientHighlight && (view.Id == this._activeClient.Handle), 
                    this._configuration.ActiveClientHighlightThickness);

                if (!view.IsActive)
                {
                    _logger.Verbose("ThumbnailManager.RefreshThumbnails: Showing {Title}", view.Title);
                    view.Show();
                    this._refreshThumbnailZOrder = true;
                    visibleCount++;
                }
                else
                {
                    view.Refresh(forceRefresh);
                    visibleCount++;
                }
                if (ActivationTrace.Current is { } trace && view.Id == _activeClient.Handle)
                    trace.Record("PollHighlight", view.Id, _configuration.EnableActiveClientHighlight ? 1 : 0);
            }

            this.RestoreThumbnailZOrder();
            this.EnableViewEvents();

            _logger.Verbose("ThumbnailManager.RefreshThumbnails: Refresh cycle complete. Visible={Visible}, Hidden={Hidden}, ForceRefresh={ForceRefresh}",
                visibleCount, hiddenCount, forceRefresh);
        }

        private void RaiseActivatedThumbnail(IThumbnailView view)
        {
            // Raise immediately after requesting source focus and submitting its frame;
            // do not wait for layout updates or the periodic refresh.
            this._thumbnailActivationOrder.Remove(view.Id);
            this._thumbnailActivationOrder.Add(view.Id);
            this._refreshThumbnailZOrder = true;

            if (!this._configuration.ShowThumbnailsAlwaysOnTop || !view.IsActive
                || this._configuration.IsThumbnailDisabled(view.Title)
                || this._configuration.HideActiveClientThumbnail)
            {
                return;
            }

            if (!view.RestoreAndBringToFront())
            {
                _logger.Warning("ThumbnailManager.RaiseActivatedThumbnail: Failed to raise {Title}. Win32Error={Error}",
                    view.Title, Marshal.GetLastWin32Error());
            }
        }

        private void RestoreThumbnailZOrder()
        {
            if (!this._refreshThumbnailZOrder || !this._configuration.ShowThumbnailsAlwaysOnTop)
            {
                return;
            }

            // Keep interactive thumbnail menus above their previews. Retain the
            // dirty flag so normal MRU order is restored after the menu closes.
            if (_thumbnailViews.Values.Any(view => view.IsContextMenuOpen)) return;

            this._refreshThumbnailZOrder = false;
            foreach (IntPtr handle in this._thumbnailActivationOrder)
            {
                if (this._thumbnailViews.TryGetValue(handle, out IThumbnailView view) && view.IsActive)
                {
                    _logger.Verbose("ThumbnailManager.RestoreThumbnailZOrder: Restoring and raising {Title}", view.Title);
                    if (!view.RestoreAndBringToFront())
                    {
                        _logger.Warning("ThumbnailManager.RestoreThumbnailZOrder: Failed to raise {Title}. Win32Error={Error}",
                            view.Title, Marshal.GetLastWin32Error());
                        this._refreshThumbnailZOrder = true;
                    }
                }
            }
        }

        private Size _appliedThumbnailSize;
        private Size _resizeAllDefault;
        private Size _resizeAllOrigin;
        private Dictionary<string, Size> _resizeAllSizes = new();

        public void BeginResizeAll(IntPtr id)
        {
            _resizeAllSizes = _configuration.PerClientThumbnailSizes
                .Where(entry => _configuration.GetThumbnailRegion(entry.Key) == null).ToDictionary(entry => entry.Key, entry => entry.Value);
            foreach (var view in _thumbnailViews.Values)
            {
                view.ZoomOut();
                if (_configuration.GetThumbnailRegion(view.Title) == null) _resizeAllSizes[view.Title] = view.ThumbnailSize;
            }
            _resizeAllDefault = _configuration.ThumbnailSize;
            _resizeAllOrigin = _thumbnailViews[id].ThumbnailSize;
        }

        public void UpdateThumbnailsSize()
        {
            InvalidateThumbnailUndo();
            Size requested = _configuration.ThumbnailSize;
            // Workspace dimensions set the default; individual overrides retain their ratios.
            if (!_appliedThumbnailSize.IsEmpty && _appliedThumbnailSize != _configuration.ThumbnailSize)
            {
                double scale = _configuration.ThumbnailSize.Width != _appliedThumbnailSize.Width
                    ? (double)_configuration.ThumbnailSize.Width / _appliedThumbnailSize.Width
                    : (double)_configuration.ThumbnailSize.Height / _appliedThumbnailSize.Height;
                if (_configuration.MaintainThumbnailAspectRatio)
                    _configuration.ThumbnailSize = ScaleSize(_appliedThumbnailSize, scale);
                foreach (var title in _configuration.PerClientThumbnailSizes.Keys.ToArray())
                    if (_configuration.GetThumbnailRegion(title) == null)
                        _configuration.PerClientThumbnailSizes[title] = ScaleSize(_configuration.PerClientThumbnailSizes[title], scale);
            }
            ApplyThumbnailSizes();
            if (requested != _configuration.ThumbnailSize)
                _ = _mediator.Publish(new ThumbnailActiveSizeUpdated(_configuration.ThumbnailSize));
        }

        private Size ScaleSize(Size size, double scale)
        {
            var min = _configuration.ThumbnailMinimumSize;
            var max = _configuration.ThumbnailMaximumSize;
            double lower = Math.Max((double)min.Width / size.Width, (double)min.Height / size.Height);
            double upper = Math.Min((double)max.Width / size.Width, (double)max.Height / size.Height);
            scale = lower <= upper ? Math.Clamp(scale, lower, upper) : upper;
            return new(Math.Clamp((int)Math.Round(size.Width * scale), min.Width, max.Width),
                Math.Clamp((int)Math.Round(size.Height * scale), min.Height, max.Height));
        }

        private void ApplyThumbnailSizes()
        {
            bool wasIgnoring = _ignoreViewEvents;
            _ignoreViewEvents = true;
            try
            {
                foreach (var view in _thumbnailViews.Values)
                {
                    view.ZoomOut();
                    view.ThumbnailSize = _configuration.GetThumbnailSize(view.Title);
                    view.Refresh(false);
                }
                _appliedThumbnailSize = _configuration.ThumbnailSize;
            }
            finally { _ignoreViewEvents = wasIgnoring; }
        }
        
        public void UpdateThumbnailFrames()
        {
            _logger.Verbose("ThumbnailManager.UpdateThumbnailFrames: Updating frames for {ThumbnailCount} thumbnails. ShowFrames={ShowFrames}", 
                this._thumbnailViews.Count, this._configuration.ShowThumbnailFrames);
            this.DisableViewEvents();

            foreach (KeyValuePair<IntPtr, IThumbnailView> entry in this._thumbnailViews)
            {
                entry.Value.SetFrames(this._configuration.ShowThumbnailFrames && _configuration.GetThumbnailRegion(entry.Value.Title) == null);
            }

            this.EnableViewEvents();
        }

        public void UpdateThumbnailTitleFont()
        {
            _logger.Verbose("ThumbnailManager.UpdateThumbnailTitleFont: Updating title font for {ThumbnailCount} thumbnails", this._thumbnailViews.Count);
            this.DisableViewEvents();

            foreach (KeyValuePair<IntPtr, IThumbnailView> entry in this._thumbnailViews)
            {
                entry.Value.TitleFontSettings = this._configuration.TitleFontSettings;
            }

            this.EnableViewEvents();
        }

        private void EnableViewEvents()
        {
            _logger.Verbose("ThumbnailManager: Enabling view events");
            this._ignoreViewEvents = false;
        }

        private void DisableViewEvents()
        {
            _logger.Verbose("ThumbnailManager: Disabling view events");
            this._ignoreViewEvents = true;
        }

        private void SwitchActiveClient(IntPtr foregroundClientHandle, string foregroundClientTitle, bool minimizePrevious = true)
        {
            if (this._activeClient.Handle == foregroundClientHandle)
            {
                this._activeClient.Title = foregroundClientTitle;
                _logger.Verbose("ThumbnailManager.SwitchActiveClient: Client already active, skipping");
                return;
            }

            _logger.Verbose("ThumbnailManager.SwitchActiveClient: Switching active client to {Title} (Handle: 0x{Handle:X})", foregroundClientTitle, foregroundClientHandle);

            if (minimizePrevious && this._activeClient.Handle != IntPtr.Zero && this._configuration.MinimizeInactiveClients && !this._configuration.IsPriorityClient(this._activeClient.Title))
            {
                _logger.Verbose("ThumbnailManager.SwitchActiveClient: Minimizing previous active client {Title}", this._activeClient.Title);
                this._windowManager.MinimizeWindow(this._activeClient.Handle, false);
            }

            ActivationTrace.Current?.Record("Selected", foregroundClientHandle, _activeClient.Handle);
            if (_outgoing.Count != 0 && _thumbnailViews.TryGetValue(foregroundClientHandle, out var current))
                _outgoing.Remove(current);
            this._activeClient = (foregroundClientHandle, foregroundClientTitle);
            this._thumbnailActivationOrder.Remove(foregroundClientHandle);
            this._thumbnailActivationOrder.Add(foregroundClientHandle);
            this._refreshThumbnailZOrder = true;
        }

        private void ThumbnailViewFocused(IntPtr id)
        {
            if (this._isHoverEffectActive || !_thumbnailViews.TryGetValue(id, out var view))
            {
                _logger.Verbose("ThumbnailManager.ThumbnailViewFocused: Hover already active, skipping");
                return;
            }

            _logger.Verbose("ThumbnailManager.ThumbnailViewFocused: Thumbnail focused (Handle: 0x{Handle:X})", id);
            this._isHoverEffectActive = true;
            _hoveredThumbnailId = id;

            view.SetTopMost(true);
            view.SetOpacity(1.0);

            if (this._configuration.ThumbnailZoomEnabled)
            {
                _logger.Verbose("ThumbnailManager.ThumbnailViewFocused: Zooming in with factor {Factor}", this._configuration.ThumbnailZoomFactor);
                this.ThumbnailZoomIn(view);
            }
        }

        private void ThumbnailViewLostFocus(IntPtr id)
        {
            if (!this._isHoverEffectActive || _hoveredThumbnailId != id)
            {
                _logger.Verbose("ThumbnailManager.ThumbnailViewLostFocus: Hover not active, skipping");
                return;
            }

            _logger.Verbose("ThumbnailManager.ThumbnailViewLostFocus: Thumbnail lost focus (Handle: 0x{Handle:X})", id);
            this._isHoverEffectActive = false;
            _hoveredThumbnailId = IntPtr.Zero;
            this._refreshThumbnailZOrder = true;
            if (_thumbnailViews.TryGetValue(id, out var view))
            {
                if (this._configuration.ThumbnailZoomEnabled)
                {
                    this.ThumbnailZoomOut(view);
                }
                view.SetOpacity(this._configuration.ThumbnailOpacity);
            }
        }

        private void ThumbnailActivated(IntPtr id)
        {
            _logger.Verbose("ThumbnailManager.ThumbnailActivated: Thumbnail activated (Handle: 0x{Handle:X})", id);
            if (_thumbnailViews.TryGetValue(id, out var view)) ActivateClient(view, IntPtr.Zero, IntPtr.Zero, saveLayouts: true);
        }

        private void ActivateClient(IThumbnailView view, IntPtr predicted, IntPtr previous, bool saveLayouts)
        {
            if (_activationInProgress || _stopped) return;
            _activationInProgress = true;
            try
            {
                SetActive(new KeyValuePair<IntPtr, IThumbnailView>(view.Id, view));
                if (predicted != IntPtr.Zero) _windowManager.PredictUpcomingClient(predicted);
                // The production affinity handler applies its masks synchronously. It must
                // never hold up the border, wake signal or initial Windows focus request.
                UpdateActivationAffinity(view.Id, predicted, previous);
                if (saveLayouts) UpdateClientLayouts();
            }
            catch (Exception ex) { _logger.Error(ex, "Client activation failed for {Title}", view.Title); }
            finally { _activationInProgress = false; }
        }

        private async void UpdateActivationAffinity(IntPtr active, IntPtr predicted, IntPtr previous)
        {
            _affinityClients = (active, predicted, previous);
            ActivationTrace.Current?.Record("Affinity", active, predicted);
            try { await _mediator.Send(new UpdateCpuAffinity(active, predicted, previous)); }
            catch (Exception ex) { _logger.Error(ex, "Updating activation CPU affinity failed"); }
        }

        private void ThumbnailDeactivated(IntPtr id, bool switchOut)
        {
            _windowManager.CancelPendingFocus();
            CancelPendingSelection();
            _logger.Verbose("ThumbnailManager.ThumbnailDeactivated: Thumbnail deactivated (Handle: 0x{Handle:X}, SwitchOut={SwitchOut})", id, switchOut);
            
            if (switchOut)
            {
                _logger.Verbose("ThumbnailManager.ThumbnailDeactivated: Activating external application");
                this._windowManager.ActivateWindow(this._externalApplication);
            }
            else
            {
                if (!this._thumbnailViews.TryGetValue(id, out IThumbnailView view))
                {
                    _logger.Warning("ThumbnailManager.ThumbnailDeactivated: Thumbnail view not found for handle 0x{Handle:X}", id);
                    return;
                }

                _logger.Verbose("ThumbnailManager.ThumbnailDeactivated: Minimizing window {Title}", view.Title);
                this._windowManager.MinimizeWindow(view.Id, true);
                this.RefreshThumbnails();
            }
        }

        private async void ThumbnailViewResized(IntPtr id)
        {
            if (this._ignoreViewEvents)
            {
                _logger.Verbose("ThumbnailManager.ThumbnailViewResized: View events disabled, ignoring");
                return;
            }

            _logger.Verbose("ThumbnailManager.ThumbnailViewResized: Thumbnail resized (Handle: 0x{Handle:X})", id);
            IThumbnailView view = this._thumbnailViews[id];

            if (_configuration.GetThumbnailRegion(view.Title) != null) { ApplyRegionLayout(); return; }
            if (ApplySelectionResize(view)) return;
            if (view.IsResizingAll && !_resizeAllOrigin.IsEmpty)
            {
                double scale = (double)view.ThumbnailSize.Width / _resizeAllOrigin.Width;
                // One common factor preserves relative sizes, including at a size limit.
                double lower = 0, upper = double.MaxValue;
                foreach (var size in _resizeAllSizes.Values.Append(_resizeAllDefault))
                {
                    lower = Math.Max(lower, Math.Max((double)_configuration.ThumbnailMinimumSize.Width / size.Width,
                        (double)_configuration.ThumbnailMinimumSize.Height / size.Height));
                    upper = Math.Min(upper, Math.Min((double)_configuration.ThumbnailMaximumSize.Width / size.Width,
                        (double)_configuration.ThumbnailMaximumSize.Height / size.Height));
                }
                scale = lower <= upper ? Math.Clamp(scale, lower, upper) : 1;
                foreach (var entry in _resizeAllSizes)
                    _configuration.PerClientThumbnailSizes[entry.Key] = ScaleSize(entry.Value, scale);
                _configuration.ThumbnailSize = ScaleSize(_resizeAllDefault, scale);
                ApplyThumbnailSizes();
                await _mediator.Publish(new ThumbnailActiveSizeUpdated(_configuration.ThumbnailSize));
            }
            else
            {
                _configuration.PerClientThumbnailSizes[view.Title] = view.ThumbnailSize;
                view.Refresh(false);
            }
        }

        private void ThumbnailViewMoved(IntPtr id)
        {
            if (this._ignoreViewEvents)
            {
                _logger.Verbose("ThumbnailManager.ThumbnailViewMoved: View events disabled, ignoring");
                return;
            }

            _logger.Verbose("ThumbnailManager.ThumbnailViewMoved: Thumbnail moved (Handle: 0x{Handle:X})", id);
            IThumbnailView view = this._thumbnailViews[id];
            if (_configuration.GetThumbnailRegion(view.Title) != null) { ApplyRegionLayout(); return; }
            if (ApplySelectionMove(view)) return;
            view.Refresh(false);
            this.EnqueueLocationChange(view);
        }

        // Checks whether currently active window belongs to an EVE client or its thumbnail
        private bool IsClientWindowActive(IntPtr windowHandle)
        {
            if (windowHandle == IntPtr.Zero)
            {
                return false;
            }

            foreach (KeyValuePair<IntPtr, IThumbnailView> entry in this._thumbnailViews)
            {
                IThumbnailView view = entry.Value;

                if (view.IsKnownHandle(windowHandle))
                {
                    return true;
                }
            }

            return false;
        }

        // Check whether the currently active window belongs to EVE-O Preview itself
        private bool IsMainWindowActive(IntPtr windowHandle)
        {
            return _hunterMap?.Handle == windowHandle || this._processMonitor.GetMainProcess().MainWindowHandle == windowHandle;
        }

        private void ThumbnailZoomIn(IThumbnailView view)
        {
            _logger.Verbose("ThumbnailManager.ThumbnailZoomIn: Zooming in on thumbnail {Title}", view.Title);
            this.DisableViewEvents();

            view.ZoomIn(ViewZoomAnchorConverter.Convert(this._configuration.ThumbnailZoomAnchor), this._configuration.ThumbnailZoomFactor);
            view.Refresh(false);

            this.EnableViewEvents();
        }

        private void ThumbnailZoomOut(IThumbnailView view)
        {
            _logger.Verbose("ThumbnailManager.ThumbnailZoomOut: Zooming out on thumbnail {Title}", view.Title);
            this.DisableViewEvents();

            view.ZoomOut();
            view.Refresh(false);

            this.EnableViewEvents();
        }


        private void ApplyClientLayout(IntPtr clientHandle, string clientTitle)
        {
            if (!this._configuration.EnableClientLayoutTracking)
            {
                _logger.Verbose("ThumbnailManager.ApplyClientLayout: Client layout tracking disabled, skipping");
                return;
            }

            if (!CanTrackClientLayout(clientHandle, clientTitle))
            {
                _logger.Verbose("ThumbnailManager.ApplyClientLayout: Default client title, skipping layout");
                return;
            }

            ClientLayout clientLayout = this._configuration.GetClientLayout(clientTitle);

            if (clientLayout == null)
            {
                _logger.Verbose("ThumbnailManager.ApplyClientLayout: No layout found for {Title}", clientTitle);
                return;
            }

            _windowManager.ApplyClientLayout(clientHandle, clientLayout);
        }

        private void UpdateClientLayouts()
        {
            if (!this._configuration.EnableClientLayoutTracking)
            {
                _logger.Verbose("ThumbnailManager.UpdateClientLayouts: Client layout tracking disabled, skipping");
                return;
            }

            _logger.Verbose("ThumbnailManager.UpdateClientLayouts: Updating layouts for {ThumbnailCount} clients", this._thumbnailViews.Count);

            bool changed = false;
            foreach (IThumbnailView view in _thumbnailViews.Values)
            {
                // Login windows share one profile key. Only the selected login
                // screen may update it; another waiting window has no newer input.
                if (view.Title == DEFAULT_CLIENT_TITLE && view.Id != _activeClient.Handle) continue;
                if (CanTrackClientLayout(view.Id, view.Title))
                    changed |= CaptureClientLayout(view.Id, view.Title);
            }
            if (changed) _ = SaveLayoutChanges();
        }

        private bool CaptureClientLayout(IntPtr handle, string title)
        {
            if (_windowManager.IsWindowMinimized(handle)) return false;
            var position = _windowManager.GetWindowPosition(handle);
            int width = position.Right - position.Left, height = position.Bottom - position.Top;
            bool maximized = _windowManager.IsWindowMaximized(handle);
            if (width <= 0 || height <= 0 || (!maximized && !IsValidWindowPosition(position.Left, position.Top, width, height)))
                return false;
            var saved = _configuration.GetClientLayout(title);
            if (saved != null && saved.X == position.Left && saved.Y == position.Top
                && saved.Width == width && saved.Height == height && saved.IsMaximized == maximized) return false;
            _configuration.SetClientLayout(title, new ClientLayout(position.Left, position.Top, width, height, maximized));
            return true;
        }

        private bool CaptureEnteringLogin(ICollection<IProcessInfo> updated)
        {
            if (!_configuration.EnableClientLayoutTracking || !_configuration.PreserveClientPositionOnLogout || updated.Count == 0)
                return false;
            // A direct login need not activate a preview. Capture its geometry
            // before applying the character layout. If several windows enter in
            // the same poll, enumeration order cannot identify the user's window.
            var entering = updated.Where(process => process.EnteredCharacterFromInitialLogin).ToArray();
            if (entering.Length == 0) return false;
            var owner = entering[0];
            if (entering.Length > 1)
            {
                var foreground = _windowManager.GetForegroundWindowHandle();
                owner = entering.FirstOrDefault(process => process.MainWindowHandle == foreground)
                    ?? entering.FirstOrDefault(process => process.MainWindowHandle == _activeClient.Handle);
            }
            return owner != null && CaptureClientLayout(owner.MainWindowHandle, DEFAULT_CLIENT_TITLE);
        }

        private async Task SaveLayoutChanges()
        {
            try { await _mediator.Send(new SaveConfiguration()); }
            catch (Exception ex) { _logger.Error(ex, "Could not save window and thumbnail layouts"); }
        }

        private void EnqueueLocationChange(IThumbnailView view)
        {
            if (PreserveLoggedOutThumbnailPosition(view)) return;
            _logger.Verbose("ThumbnailManager.EnqueueLocationChange: Enqueueing location change for {Title} at ({X},{Y})", 
                view.Title, view.ThumbnailLocation.X, view.ThumbnailLocation.Y);
            
            string activeClientTitle = this._activeClient.Title;
            this._configuration.SetThumbnailLocation(view.Title, activeClientTitle, view.ThumbnailLocation);

            lock (this._locationChangeNotificationSyncRoot)
            {
                if (this._enqueuedLocationChangeNotification.Handle == IntPtr.Zero)
                {
                    this._enqueuedLocationChangeNotification = (view.Id, view.Title, activeClientTitle, view.ThumbnailLocation, ThumbnailManager.DEFAULT_LOCATION_CHANGE_NOTIFICATION_DELAY);
                    return;
                }

                if ((this._enqueuedLocationChangeNotification.Handle == view.Id) &&
                    (this._enqueuedLocationChangeNotification.ActiveClient == activeClientTitle))
                {
                    _logger.Verbose("ThumbnailManager.EnqueueLocationChange: Resetting delay for {Title}", view.Title);
                    this._enqueuedLocationChangeNotification.Delay = ThumbnailManager.DEFAULT_LOCATION_CHANGE_NOTIFICATION_DELAY;
                    this._enqueuedLocationChangeNotification.Title = view.Title;
                    this._enqueuedLocationChangeNotification.Location = view.ThumbnailLocation;
                    return;
                }

                _logger.Verbose("ThumbnailManager.EnqueueLocationChange: Publishing previous queued notification for {Title}", 
                    this._enqueuedLocationChangeNotification.Title);
                this.RaiseThumbnailLocationUpdatedNotification(this._enqueuedLocationChangeNotification.Title);
                this._enqueuedLocationChangeNotification = (view.Id, view.Title, activeClientTitle, view.ThumbnailLocation, ThumbnailManager.DEFAULT_LOCATION_CHANGE_NOTIFICATION_DELAY);
            }
        }

        private bool TryDequeueLocationChange(out (IntPtr Handle, string Title, string ActiveClient, Point Location) change)
        {
            lock (this._locationChangeNotificationSyncRoot)
            {
                change = (IntPtr.Zero, null, null, Point.Empty);

                if (this._enqueuedLocationChangeNotification.Handle == IntPtr.Zero)
                {
                    return false;
                }

                this._enqueuedLocationChangeNotification.Delay--;

                if (this._enqueuedLocationChangeNotification.Delay > 0)
                {
                    return false;
                }

                change = (this._enqueuedLocationChangeNotification.Handle, this._enqueuedLocationChangeNotification.Title, this._enqueuedLocationChangeNotification.ActiveClient, this._enqueuedLocationChangeNotification.Location);
                _logger.Verbose("ThumbnailManager.TryDequeueLocationChange: Dequeueing location change for {Title}", change.Title);
                this._enqueuedLocationChangeNotification = (IntPtr.Zero, null, null, Point.Empty, -1);

                return true;
            }
        }

        private void RaiseThumbnailLocationUpdatedNotification(string title)
        {
            if (string.IsNullOrEmpty(title) || (title == ThumbnailManager.DEFAULT_CLIENT_TITLE))
            {
                _logger.Verbose("ThumbnailManager.RaiseThumbnailLocationUpdatedNotification: Invalid title, skipping");
                return;
            }

            _logger.Verbose("ThumbnailManager.RaiseThumbnailLocationUpdatedNotification: Saving configuration");
            _ = SaveLayoutChanges();
        }

        private bool CanTrackClientLayout(IntPtr handle, string title)
        {
            if (title != DEFAULT_CLIENT_TITLE) return true;
            // Historically login windows were never tracked. Opting in allows only
            // the first login screen to read/write the shared EVE layout.
            return _configuration.PreserveClientPositionOnLogout
                && _processMonitor.LookupCachedProcessByWindowHandle(handle) is { IsLoginClient: true, HasEnteredCharacterSession: false };
        }

        private bool IsLoggedOutThumbnail(IThumbnailView view) =>
            view.Title == DEFAULT_CLIENT_TITLE
            && _processMonitor.LookupCachedProcessByWindowHandle(view.Id) is { IsLoginClient: true, HasEnteredCharacterSession: true };

        private bool PreserveLoggedOutThumbnailPosition(IThumbnailView view) =>
            _configuration.PreserveThumbnailPositionOnLogout && IsLoggedOutThumbnail(view)
            && _configuration.GetThumbnailRegion(view.Title) == null;

        private Point GetLoginThumbnailLocation(string activeClient) =>
            _configuration.GetThumbnailLocation(DEFAULT_CLIENT_TITLE, activeClient, _configuration.LoginThumbnailLocation);

        private void SaveThumbnailLocation(IThumbnailView view, string activeClient, Point location)
        {
            if (!PreserveLoggedOutThumbnailPosition(view))
                _configuration.SetThumbnailLocation(view.Title, activeClient, location);
        }

        private bool IsManageableThumbnail(IThumbnailView view)
        {
            bool result = view.Title != ThumbnailManager.DEFAULT_CLIENT_TITLE;
            _logger.Verbose("ThumbnailManager.IsManageableThumbnail: {Title} - Manageable={Result}", view.Title, result);
            return result;
        }

        private bool IsValidWindowPosition(int left, int top, int width, int height)
        {
            bool valid = (left > ThumbnailManager.WINDOW_POSITION_THRESHOLD_LOW) && (left < ThumbnailManager.WINDOW_POSITION_THRESHOLD_HIGH)
                    && (top > ThumbnailManager.WINDOW_POSITION_THRESHOLD_LOW) && (top < ThumbnailManager.WINDOW_POSITION_THRESHOLD_HIGH)
                    && (width > ThumbnailManager.WINDOW_SIZE_THRESHOLD) && (height > ThumbnailManager.WINDOW_SIZE_THRESHOLD);
            
            if (!valid)
            {
                _logger.Verbose("ThumbnailManager.IsValidWindowPosition: Invalid position ({Left},{Top}) {Width}x{Height}", left, top, width, height);
            }
            return valid;
        }
    }
}
