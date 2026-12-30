using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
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
    internal static HttpMessageHandler CreateMapExport() => MapExport();

    private static ExportHandler MapExport() => new()
    {
        MapDatasets = new Dictionary<string, string>
        {
            ["mapRegions"] = """
                {"_key":10000001,"name":{"en":"East"}}
                {"_key":10000002,"name":{"en":"West"}}
                {"_key":11000001,"name":{"en":"A-R00001"}}
                """,
            ["mapSolarSystems"] = """
                {"_key":30000001,"regionID":10000001,"name":{"en":"North","de":"Nord"},"securityStatus":0.45,"position2D":{"x":5e15,"y":7e15}}
                {"_key":30000002,"regionID":10000002,"name":{"en":"South"},"securityStatus":0.0001,"position2D":{"x":-6e15,"y":-8e15}}
                {"_key":30000003,"regionID":10000002,"name":{"en":"Rim"},"securityStatus":-0.145,"position2D":{"x":-7e15,"y":0}}
                {"_key":30000004,"regionID":10000002,"name":{"en":"Island"},"securityStatus":0,"position2D":{"x":1e15,"y":1e15}}
                {"_key":31000001,"regionID":11000001,"name":{"en":"J000001"},"securityStatus":-1,"position":{"x":8e18,"y":0,"z":-9e18}}
                {"_key":31000002,"regionID":11000001,"name":{"en":"J000002"},"securityStatus":-1,"position":{"x":9e18,"y":0,"z":-9e18}}
                """,
            ["mapStargates"] = """
                {"_key":50000001,"solarSystemID":30000002,"destination":{"solarSystemID":30000001,"stargateID":50000002}}
                {"_key":50000002,"solarSystemID":30000001,"destination":{"solarSystemID":30000002,"stargateID":50000001}}
                {"_key":50000003,"solarSystemID":30000003,"destination":{"solarSystemID":30000002,"stargateID":50000004}}
                {"_key":50000004,"solarSystemID":30000002,"destination":{"solarSystemID":30000003,"stargateID":50000003}}
                """
        }
    };

    [Fact]
    public async Task StarMapUsesInstalledSchematicAndKeepsSystemsWithoutGates()
    {
        string root = Directory.CreateTempSubdirectory("eve-map-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        var stop = TestContext.Current.CancellationToken;
        try
        {
            using (var service = new StaticDataService(root, logger, MapExport()))
            {
                Assert.Null(await service.ReadStarMapAsync(stop));
                Assert.Empty(Directory.GetFiles(root));
                Assert.True((await service.UpdateStaticDataAsync()).Success);
            }

            using var offline = new StaticDataService(root, logger, new ExportHandler { Broken = true });
            var map = Assert.IsType<StarMap>(await offline.ReadStarMapAsync(stop));
            Assert.Equal(42, map.Build);
            Assert.Equal(6, map.Systems.Count);
            var nodes = map.Systems.ToDictionary(s => s.Id);
            Assert.Equal(new MapSystem(30000001, "North", "East", 0.5, 5, -7), nodes[30000001]);
            Assert.Equal(new MapSystem(30000002, "South", "West", 0.1, -6, 8), nodes[30000002]);
            Assert.Equal(-0.1, nodes[30000003].Security);
            Assert.Equal(0, nodes[30000004].Security);
            Assert.True(nodes[30000004].Schematic);
            Assert.Equal(30000001, offline.FindSystem("Nord"));
            Assert.Equal(2, map.Systems.Count(s => !s.Schematic));
            double right = map.Systems.Where(s => s.Schematic).Max(s => s.X);
            Assert.All(map.Systems.Where(s => !s.Schematic), s => Assert.True(s.X > right));
            Assert.Equal(map.Systems.Count, map.Systems.Select(s => (s.X, s.Y)).Distinct().Count());
            Assert.Equal(new[] { new MapGate(30000001, 30000002), new MapGate(30000002, 30000003) }, map.Gates);
            Assert.Throws<NotSupportedException>(() => ((IList<MapSystem>)map.Systems).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<MapGate>)map.Gates).Clear());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task StarMapIsSharedUntilReplacementAndRetriesAnIncompleteGraph()
    {
        string root = Directory.CreateTempSubdirectory("eve-map-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        var stop = TestContext.Current.CancellationToken;
        try
        {
            var handler = MapExport();
            using var service = new StaticDataService(root, logger, handler);
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = Assert.Single(Directory.GetFiles(root, "sde-*.sqlite")), Pooling = false }.ToString()))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "UPDATE blocks SET dataset='missing' WHERE dataset='mapStargates'";
                command.ExecuteNonQuery();
                Assert.Null(await service.ReadStarMapAsync(stop));
                command.CommandText = "UPDATE blocks SET dataset='mapStargates' WHERE dataset='missing'";
                command.ExecuteNonQuery();
            }
            var first = service.ReadStarMapAsync(stop);
            var second = service.ReadStarMapAsync(stop);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ReadStarMapAsync(new CancellationToken(true)));
            var map = Assert.IsType<StarMap>(await first);
            Assert.Same(map, await second);
            Assert.Same(map, await service.ReadStarMapAsync(stop));
            handler.Build++;
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            var next = Assert.IsType<StarMap>(await service.ReadStarMapAsync(stop));
            Assert.NotSame(map, next);
            Assert.Equal(42, map.Build);
            Assert.Equal(43, next.Build);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(30000001)]
    [InlineData(39999999)]
    public async Task InvalidGatesDoNotCreateRoutesOrBreakOtherLookups(int endpoint)
    {
        string root = Directory.CreateTempSubdirectory("eve-map-").FullName;
        using var logger = new LoggerConfiguration().CreateLogger();
        try
        {
            var handler = MapExport();
            handler.MapDatasets = new Dictionary<string, string>(handler.MapDatasets)
            {
                ["mapStargates"] = handler.MapDatasets["mapStargates"] + "\n" + $$$"""
                    {"_key":50000005,"solarSystemID":30000001,"destination":{"solarSystemID":{{{endpoint}}},"stargateID":50000006}}
                    """
            };
            using var service = new StaticDataService(root, logger, handler);
            Assert.True((await service.UpdateStaticDataAsync()).Success);
            Assert.Null(await service.ReadStarMapAsync(TestContext.Current.CancellationToken));
            Assert.Equal(30000001, service.FindSystem("Nord"));
        }
        finally { Directory.Delete(root, true); }
    }
}
