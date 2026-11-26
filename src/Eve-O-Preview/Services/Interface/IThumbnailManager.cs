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

using EveOPreview.View;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace EveOPreview.Services
{
    public interface IThumbnailManager
    {
        void Start();
        void Stop();
        // UI work stops before this returns. Confirmed session shutdown may finish
        // native input cleanup asynchronously within the presenter's wait budget.
        Task StopAsync(bool sessionEnding) { Stop(); return Task.CompletedTask; }

        void UpdateThumbnailsSize();
        void BeginResizeAll(IntPtr id);
        void ToggleThumbnailSelection(IntPtr id);
        void ClearThumbnailSelection();
        void RemoveThumbnailSelection(IntPtr id);
        bool BeginSelectionTransform(IntPtr id, bool resize);
        void EndSelectionTransform(IntPtr id);
        bool CanUndoThumbnailEdit { get; }
        void BeginThumbnailEdit(IntPtr id, ThumbnailEditKind kind, bool selected = false);
        void CompleteThumbnailEdit(IntPtr id);
        Task UndoThumbnailEdit();
        void ApplyRuntimeSettings();
        void ApplyLogoutThumbnailPositionSetting();
        void ApplyRegionLayout();
        void SetRegionEditCancel(Action cancel);
        Task UndockThumbnail(IntPtr id);
        Task<bool> DockThumbnail(IntPtr id, string regionId);
        void UpdateThumbnailFrames();
        void UpdateThumbnailTitleFont();
        void RegisterAllHotkeys();
        string HotkeyRegistrationWarning { get; }
        IReadOnlyList<FormattableString> HotkeyRegistrationWarnings => Array.Empty<FormattableString>();

        IThumbnailView GetClientByTitle(string title);
        IThumbnailView GetClientByPointer(System.IntPtr ptr);
        IThumbnailView GetActiveClient();
        Dictionary<IntPtr, IThumbnailView> GetAllKnownClients();
    }

    public enum ThumbnailEditKind { Geometry, ResizeAll, CycleSkip }
}
