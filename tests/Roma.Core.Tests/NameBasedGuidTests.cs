using Roma.Core.Days;
using Xunit;

namespace Roma.Core.Tests;

public class NameBasedGuidTests
{
    private static readonly Guid DnsNamespace = new("6ba7b810-9dad-11d1-80b4-00c04fd430c8");

    [Fact]
    public void Matches_the_standard_version_5_result()
    {
        // The well-known UUID v5 of "python.org" in the DNS namespace.
        Assert.Equal(new Guid("886313e1-3b8a-5372-9b90-0c9aee199e5d"), NameBasedGuid.Create(DnsNamespace, "python.org"));
    }

    [Fact]
    public void Routine_check_ids_are_stable_and_version_5()
    {
        var itemId = new Guid("0b9f0f4e-6a3c-4d7e-8e2a-1f5c3b7d9a10");
        var day = new DateOnly(2026, 12, 22);

        var id = RoutineCheck.IdFor(itemId, day);

        Assert.Equal(id, RoutineCheck.IdFor(itemId, day));
        Assert.Equal(5, id.Version);
        Assert.Equal(NameBasedGuid.Create(NameBasedGuid.RoutineCheckNamespace, "0b9f0f4e-6a3c-4d7e-8e2a-1f5c3b7d9a10/2026-12-22"), id);
    }

    [Fact]
    public void Routine_check_ids_differ_by_item_and_by_day()
    {
        var itemId = Guid.NewGuid();
        var day = new DateOnly(2026, 12, 22);

        Assert.NotEqual(RoutineCheck.IdFor(itemId, day), RoutineCheck.IdFor(itemId, day.AddDays(1)));
        Assert.NotEqual(RoutineCheck.IdFor(itemId, day), RoutineCheck.IdFor(Guid.NewGuid(), day));
    }
}
