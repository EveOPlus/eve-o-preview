using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.StaticData;
using EveOPreview.UI;
using Microsoft.Data.Sqlite;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class StaticDataTests
{
    [Fact]
    public async Task EsiDefinitionsComeFromPublishedTypesAndDogmaInTheInstalledGeneration()
    {
        string root = Directory.CreateTempSubdirectory("eve-esi-static-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        var stop = TestContext.Current.CancellationToken;
        try
        {
            using (var service = new StaticDataService(root, logger, new EsiExportHandler()))
            {
                Assert.Same(EsiStaticCatalog.Empty, await service.ReadEsiCatalogAsync(stop));
                Assert.Empty(Directory.GetFiles(root));
                Assert.True((await service.UpdateStaticDataAsync()).Success);
            }

            using var offline = new StaticDataService(root, logger, new ExportHandler { Broken = true });
            var catalog = await offline.ReadEsiCatalogAsync(stop);
            Assert.Equal(42, catalog.Build);
            Assert.Equal(new[]
            {
                new EsiSkillDefinition(980001, "Future Skill 42", 980, "Advanced Tests", 8),
                new EsiSkillDefinition(3300, "Sample Gunnery", 255, "Synthetic Gunnery", 1),
                new EsiSkillDefinition(3301, "Sample Turret", 255, "Synthetic Gunnery", 2)
            }, catalog.Skills);
            Assert.Throws<NotSupportedException>(() => ((IList<EsiSkillDefinition>)catalog.Skills).Clear());
            Assert.Equal(new long[] { 910001, 910002, 920001, 920002 }, catalog.Implants.Keys.Order());
            Assert.Null(catalog.Implants[910001].Family);
            Assert.Equal(1, catalog.Implants[910001].Slot);
            Assert.Null(catalog.Implants[910002].Family);
            Assert.Equal(5, catalog.Implants[910002].Slot);
            Assert.Equal(("Solar Wind", 2), catalog.Implants[920001]);
            Assert.Equal(("Solar Wind", 6), catalog.Implants[920002]);
            Assert.Equal(0, offline.CachedItems);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task EsiCatalogIsSharedUntilReplacementAndCallerCancellationDoesNotInvalidateIt()
    {
        string root = Directory.CreateTempSubdirectory("eve-esi-static-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        var stop = TestContext.Current.CancellationToken;
        try
        {
            var handler = new EsiExportHandler();
            using var service = new StaticDataService(root, logger, handler);
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            var first = service.ReadEsiCatalogAsync(stop);
            var second = service.ReadEsiCatalogAsync(stop);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ReadEsiCatalogAsync(new CancellationToken(true)));
            var original = await first;
            Assert.Same(original, await second);
            Assert.Same(original, await service.ReadEsiCatalogAsync(stop));
            handler.Build = 43;
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            var replacement = await service.ReadEsiCatalogAsync(stop);
            Assert.NotSame(original, replacement);
            Assert.Same(replacement, await service.ReadEsiCatalogAsync(stop));
            Assert.Equal(43, replacement.Build);
            Assert.Equal("Future Skill 43", replacement.Skills[0].Name);
            Assert.Equal("Future Skill 42", original.Skills[0].Name);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task UnreadableEsiCatalogIsNotCached()
    {
        string root = Directory.CreateTempSubdirectory("eve-esi-static-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        var stop = TestContext.Current.CancellationToken;
        try
        {
            using var service = new StaticDataService(root, logger, new EsiExportHandler());
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            string path = Assert.Single(Directory.GetFiles(root, "sde-*.sqlite"));
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT data FROM blocks WHERE dataset='typeDogma'";
            var original = Assert.IsType<byte[]>(command.ExecuteScalar());
            command.CommandText = "UPDATE blocks SET data='unreadable' WHERE dataset='typeDogma'";
            command.ExecuteNonQuery();
            Assert.Same(EsiStaticCatalog.Empty, await service.ReadEsiCatalogAsync(stop));
            command.CommandText = "UPDATE blocks SET data=$original WHERE dataset='typeDogma'";
            command.Parameters.AddWithValue("$original", original);
            command.ExecuteNonQuery();
            Assert.Equal(42, (await service.ReadEsiCatalogAsync(stop)).Build);
        }
        finally { Directory.Delete(root, true); }
    }

    internal sealed class EsiExportHandler : HttpMessageHandler
    {
        internal int Build { get; set; } = 42;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string metadata = System.Text.Json.JsonSerializer.Serialize(new { _key = "sde", buildNumber = Build });
            if (request.RequestUri.AbsolutePath.EndsWith("latest.jsonl", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(metadata) });
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            {
                void Add(string dataset, string content)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(dataset + ".jsonl").Open(), new UTF8Encoding(false));
                    writer.Write(content);
                }
                Add("_sde", metadata);
                Add("dogmaAttributes", """{"_key":275,"name":"skillTimeConstant"}""");
                Add("groups", """
                    {"_key":980,"categoryID":16,"published":true,"name":{"en":"Advanced Tests"}}
                    {"_key":255,"categoryID":16,"published":true,"name":{"en":"Synthetic Gunnery"}}
                    {"_key":981,"categoryID":16,"published":false,"name":{"en":"Hidden group"}}
                    {"_key":745,"categoryID":20,"published":true,"name":{"en":"Learning"}}
                    {"_key":300,"categoryID":20,"published":true,"name":{"en":"Special implants"}}
                    """);
                Add("types", $$$"""
                    {"_key":3301,"groupID":255,"published":true,"name":{"en":"Sample Turret"}}
                    {"_key":3300,"groupID":255,"published":true,"name":{"en":"Sample Gunnery"}}
                    {"_key":980001,"groupID":980,"published":true,"name":{"en":"Future Skill {{{Build}}}"}}
                    {"_key":980002,"groupID":980,"published":false,"name":{"en":"Unpublished skill"}}
                    {"_key":980003,"groupID":981,"published":true,"name":{"en":"Unpublished group skill"}}
                    {"_key":980004,"groupID":980,"published":true,"name":{"en":"No rank"}}
                    {"_key":910001,"groupID":745,"published":true,"name":{"en":"First attribute"}}
                    {"_key":910002,"groupID":745,"published":true,"name":{"en":"Second attribute"}}
                    {"_key":910003,"groupID":745,"published":true,"name":{"en":"Weak attribute"}}
                    {"_key":920001,"groupID":300,"published":true,"name":{"en":"Low-grade Solar Wind Beta"}}
                    {"_key":920002,"groupID":300,"published":true,"name":{"en":"High-grade Solar Wind Omega"}}
                    {"_key":920003,"groupID":300,"published":false,"name":{"en":"Mid-grade Solar Wind Gamma"}}
                    {"_key":920004,"groupID":300,"published":true,"name":{"en":"Unrecognized label"}}
                    """);
                Add("typeDogma", """
                    {"_key":3300,"dogmaAttributes":[{"attributeID":275,"value":1}]}
                    {"_key":3301,"dogmaAttributes":[{"attributeID":275,"value":2}]}
                    {"_key":980001,"dogmaAttributes":[{"attributeID":275,"value":8}]}
                    {"_key":980002,"dogmaAttributes":[{"attributeID":275,"value":1}]}
                    {"_key":980003,"dogmaAttributes":[{"attributeID":275,"value":1}]}
                    {"_key":980004,"dogmaAttributes":[{"attributeID":275,"value":0}]}
                    {"_key":910001,"dogmaAttributes":[{"attributeID":331,"value":1},{"attributeID":178,"value":4}]}
                    {"_key":910002,"dogmaAttributes":[{"attributeID":175,"value":5},{"attributeID":331,"value":5}]}
                    {"_key":910003,"dogmaAttributes":[{"attributeID":176,"value":3},{"attributeID":331,"value":2}]}
                    {"_key":920001,"dogmaAttributes":[{"attributeID":331,"value":2},{"attributeID":177,"value":4}]}
                    {"_key":920002,"dogmaAttributes":[{"attributeID":331,"value":6}]}
                    {"_key":920003,"dogmaAttributes":[{"attributeID":331,"value":3}]}
                    {"_key":920004,"dogmaAttributes":[{"attributeID":331,"value":1}]}
                    """);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) });
        }
    }
}
