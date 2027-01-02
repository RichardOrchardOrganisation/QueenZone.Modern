using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

/// <summary>
/// Proves the RealData cleanup context uses the long-running command timeout rather than the
/// 30s public-request default, so macOS runners have headroom for LAN round-trips to the
/// glory11 mirror during teardown (#574).
/// </summary>
[TestFixture]
[Category(E2ECategories.Deterministic)]
public class RealDataDbTests
{
    [Test]
    public void CreateContext_UsesLongRunningCommandTimeout()
    {
        using var db = RealDataDb.CreateContext(@"Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Trusted_Connection=True");
        Assert.That(db.Database.GetCommandTimeout(), Is.EqualTo(QueenZoneSqlServerOptions.LongRunningCommandTimeoutSeconds));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(@"Server=localhost\SQLEXPRESS;Database=other")]
    [TestCase("Server=example.database.windows.net;Database=queenzone_legacy_sync")]
    [TestCase(@"Server=localhost\SQLEXPRESS;Data Source=example.invalid;Database=queenzone_legacy_sync")]
    public void UnsafeTargetsFailBeforeOpeningConnections(string? value)
    {
        Assert.Throws<InvalidOperationException>(() => RealDataDb.CreateContext(value));
    }
}
