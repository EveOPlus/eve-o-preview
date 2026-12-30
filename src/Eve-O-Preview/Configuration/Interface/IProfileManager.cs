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

using System.Collections.Generic;
using EveOPreview.Configuration.Model;
using EveOPreview.Mediator.Messages;

namespace EveOPreview.Configuration.Interface;

public interface IProfileManager
{
    string ProfileRootDirectory { get; }
    List<ProfileLocation> ProfileLocations { get; }
    List<ProfileLocation> RefreshProfileLocations();
    ProfileLocation GetDefaultProfileLocation();
    string CreateProfile(string name, string json);
    void CloneCurrentProfile();
    void DeleteCurrentProfile();
    void RenameCurrentProfile(RenameCurrentProfile request);
}
