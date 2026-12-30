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

using Cake.Common.Diagnostics;
using Cake.Frosting;
using Cake.MarkdownToPdf;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System;
using System.Linq;
using System.Reflection;

namespace Build.Tasks
{
	public sealed class Documentation : FrostingTask<Context>
	{
		public override void Run(Context context)
		{
			context.Information("Convert README.MD");

			context.MarkdownFileToPdf("readme.md", context.BinFolder + "/readme.pdf", settings =>
			{
				settings.Theme = Themes.Github;
				settings.UseAdvancedMarkdownTables();
				settings.MarkdownPipeline.UseGridTables();
				settings.MarkdownPipeline.UseAutoIdentifiers(AutoIdentifierOptions.GitHub);
				settings.MarkdownPipeline.DocumentProcessed += SetReleaseLinks;
				// Resolve the bundled licence beside the PDF after extraction.
				settings.Pdf.AdditionalPageOptions = "--keep-relative-links";
			});
		}

		private static void SetReleaseLinks(MarkdownDocument document)
		{
			// Match the guides to the SDK's source revision, even for builds ahead of master.
			var version = typeof(Documentation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
			var revision = version?.InformationalVersion.Split('+') is [_, { Length: 40 } sha] && sha.All(Uri.IsHexDigit)
				? sha : "master";

			foreach (var link in document.Descendants<LinkInline>())
			{
				if (link.Url == "src/Eve-O-Preview/LICENSE.txt")
					link.Url = "LICENSE.txt";
				else if (link.Url is string path && path.StartsWith("src/", StringComparison.Ordinal)
					&& path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
					link.Url = $"https://github.com/EveOPlus/eve-o-preview/blob/{revision}/{path}";
			}
		}
	}
}
