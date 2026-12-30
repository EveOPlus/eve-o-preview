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

using System;
using System.Drawing;
using EveOPreview.UI;

namespace EveOPreview.Services
{
    // Shared by successive window records for one OS process instance.
    public sealed class ClientWindowSession
    {
        internal bool HasEnteredCharacterSession { get; set; }
        internal Point? DetachedThumbnailLocation { get; set; }
    }

    public interface IProcessInfo
    {
        /// <summary>
        /// Window handle (HWND) for the source application's main window.
        /// </summary>
        public IntPtr MainWindowHandle { get; }

        /// <summary>
        /// New Kernel MainWindowHandle that we open for process-level operations like CPU Affinity and Priority.
        /// </summary>
        public IntPtr ProcessHandle { get; }
        // Keep the exact native title for process identity checks. Use PreviewTitle for profiles and views.
        string Title { get; }
        int ProcessId { get; }
        string ProcessName => "";
        bool IsEveClient => string.Equals(ProcessName, "ExeFile", StringComparison.OrdinalIgnoreCase);
        bool IsLoginClient => IsEveClient && string.Equals(Title, "EVE", StringComparison.OrdinalIgnoreCase);
        // Session history, not a persisted character/account identity.
        bool HasEnteredCharacterSession => IsEveClient && EveClientTitle.IsCharacter(Title);
        bool EnteredCharacterFromInitialLogin => false;
        ClientWindowSession WindowSession => null;
        string PreviewTitle => IsLoginClient ? "EVE" : IsEveClient ? EveClientTitle.Normalize(Title) : $"{ProcessName} ({ProcessId})";
    }
}
