using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Services.Esi;
using EveOPreview.Services.StaticData;
using Microsoft.Data.Sqlite;
using Serilog;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiShipTypeNamesTests : IDisposable
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("eve-ship-names-");
    private readonly Serilog.Core.Logger _logger = new LoggerConfiguration().CreateLogger();
    private readonly PreviewExport _export = new();
    private readonly StaticDataService _data;
    private readonly EsiShipTypeNames _names;

    public EsiShipTypeNamesTests()
    {
        _data = new(_root.FullName, _logger, _export);
        _names = new(_data);
    }

    [Fact]
    public async Task OnlyInstalledEnglishNamesAreUsedAndAReplacementInvalidatesCachedNames()
    {
        Assert.Null(await _names.GetNameAsync(587, Stop));
        Assert.Null(_data.Build);
        Assert.True((await _data.UpdateStaticDataAsync()).Success);
        Assert.Equal("Rifter", await _names.GetNameAsync(587, Stop));
        Assert.Null(await _names.GetNameAsync(0, Stop));
        Assert.Null(await _names.GetNameAsync(99999, Stop));
        Assert.Null(await _names.GetNameAsync(671, Stop));
        _export.Build++;
        Assert.True((await _data.UpdateStaticDataAsync()).Success);
        Assert.Equal("Updated Rifter", await _names.GetNameAsync(587, Stop));
    }

    [Fact]
    public async Task DamagedTypeDoesNotHideOtherNamesAndCancellationStopsTheCaller()
    {
        Assert.True((await _data.UpdateStaticDataAsync()).Success);
        var path = Assert.Single(_root.GetFiles("sde-*.sqlite")).FullName;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var damage = db.CreateCommand();
        damage.CommandText = "UPDATE records SET length=1 WHERE dataset='types' AND key='587'";
        Assert.Equal(1, damage.ExecuteNonQuery());
        Assert.Null(await _names.GetNameAsync(587, Stop));
        Assert.Equal("Capsule", await _names.GetNameAsync(670, Stop));
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _names.GetNameAsync(670, stopped.Token));
    }

    public void Dispose()
    {
        _data.Dispose();
        _logger.Dispose();
        _root.Delete(recursive: true);
    }
}

// Tiny versioned export for the real installed-data reader, without live EVE requests.
internal sealed class PreviewExport : HttpMessageHandler
{
    internal int Build = 1;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        Assert.Equal("developers.eveonline.com", request.RequestUri.Host);
        string meta = $$"""{"_key":"sde","buildNumber":{{Build}}}""";
        if (request.RequestUri.AbsolutePath.EndsWith("latest.jsonl", StringComparison.Ordinal))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(meta) });
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            void Add(string dataset, string records)
            {
                using var writer = new StreamWriter(zip.CreateEntry(dataset + ".jsonl").Open(), new UTF8Encoding(false));
                writer.Write(records);
            }

            Add("_sde", meta);
            Add("mapSolarSystems", """
                {"_key":30000142,"name":{"en":"Jita"}}
                {"_key":30002187,"name":{"en":"Amarr"}}
                """.Replace("Jita", Build == 1 ? "Jita" : "Updated Jita"));
            Add("groups", """
                {"_key":25,"categoryID":6,"name":{"en":"Ships"}}
                {"_key":745,"categoryID":20,"name":{"en":"Attribute Enhancers"}}
                {"_key":300,"categoryID":20,"name":{"en":"Implants"}}
                """);
            Add("types", """
                {"_key":587,"groupID":25,"name":{"zh":"Test","en":"Rifter"}}
                {"_key":670,"groupID":25,"name":{"en":"Capsule"}}
                {"_key":671,"groupID":25,"name":{"zh":"Other"}}
                {"_key":101,"groupID":745,"published":true,"name":{"en":"Training A"}}
                {"_key":102,"groupID":745,"published":true,"name":{"en":"Training B"}}
                {"_key":201,"groupID":300,"published":true,"name":{"en":"Low-grade Amulet Alpha"}}
                {"_key":202,"groupID":300,"published":true,"name":{"en":"High-grade Amulet Omega"}}
                """.Replace("Rifter", Build == 1 ? "Rifter" : "Updated Rifter")
                   .Replace("Amulet", Build == 1 ? "Amulet" : "Wedge"));
            Add("typeDogma", """
                {"_key":101,"dogmaAttributes":[{"attributeID":331,"value":1},{"attributeID":175,"value":4}]}
                {"_key":102,"dogmaAttributes":[{"attributeID":331,"value":2},{"attributeID":176,"value":5}]}
                {"_key":201,"dogmaAttributes":[{"attributeID":331,"value":1}]}
                {"_key":202,"dogmaAttributes":[{"attributeID":331,"value":6}]}
                """);
            Add("dogmaAttributes", """{"_key":331,"name":"implantness"}""");
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes.ToArray()) });
    }
}
