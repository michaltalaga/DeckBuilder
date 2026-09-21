using System.Diagnostics;

namespace DeckBuilder.ArenaReader.Tests;

public class ArenaInventoryTests
{
    private const int CardsOffset = 0x40;

    /// <summary>Arena's Core assembly after some other assembly, with Pantry's base class outside the cache as a generic instance.</summary>
    private static (FakeMono Mono, long Core, long Pantry) ArenaWithPantry()
    {
        var mono = new FakeMono();
        mono.AddAssembly("mscorlib");
        var core = mono.AddAssembly("Core");
        mono.AddClass(core, "Wizards.Mtga", "PantryServices", [new("Static", 0, Static: true)]);
        var pantryBase = mono.AddClass(0, "SharedClientCore.SharedClientCore.Code", "Pantry`1",
            [new("_containers", 0x10), new("_containersByType", 0x18)], kind: 3);
        var pantry = mono.AddClass(core, "Wizards.Mtga", "Pantry",
            [new("instance", 0, Static: true), new("currentEnvironment", 8, Static: true)], parent: pantryBase);
        return (mono, core, pantry);
    }

    /// <summary>The inventory service holding the given Arena collection dictionary.</summary>
    private static long InventoryService(FakeMono mono, long core, long cards)
    {
        var service = mono.AddClass(core, "Wotc.Mtga.Network.ServiceWrappers", "AwsInventoryServiceWrapper",
            [new("<OnInventoryUpdated>k__BackingField", 0x10), new("m_inventory", 0x38), new("<Cards>k__BackingField", CardsOffset)]);
        var inventory = mono.New(service);
        mono.Memory.Int64(inventory + CardsOffset, cards);
        return inventory;
    }

    /// <summary>Pantry.instance with a container per scope, each a Dictionary&lt;Type, object&gt; of services.</summary>
    private static void RegisterServices(FakeMono mono, long core, long pantry, params long[][] scopes)
    {
        var containerClass = mono.AddClass(core, "SharedClientCore.SharedClientCore.Code", "PantryContainer",
            [new("_constructors", 0x10), new("_references", 0x18)]);
        var containers = new List<(int, long, long)>();
        for (var scope = 0; scope < scopes.Length; scope++)
        {
            var references = mono.NewDictionary(8, 8, scopes[scope].Select((service, i) => (i + 1, 0x7000_0000L + i, service)).ToArray());
            var container = mono.New(containerClass);
            mono.Memory.Int64(container + 0x18, references);
            containers.Add((scope, scope, container));
        }
        var instance = mono.New(pantry);
        mono.Memory.Int64(instance + 0x10, mono.NewDictionary(4, 8, containers.ToArray()));
        mono.SetStatic(pantry, 0, instance);
    }

    [Fact]
    public void ReadsTheCollectionFromTheInventoryServiceInThePantry()
    {
        var (mono, core, pantry) = ArenaWithPantry();
        var cards = mono.NewDictionary(4, 4,
            (75452, 75452, 2),
            (-1, 99999, 4),  // removed
            (75454, 75454, 1),
            (12, 12, 0));    // no copies left
        var database = mono.New(mono.AddClass(core, "Wotc.Mtga.Cards.Database", "CardDatabase", [new("_cards", 0x10)]));
        RegisterServices(mono, core, pantry, [], [database, InventoryService(mono, core, cards)]);

        var result = ArenaInventory.Read(mono.Memory, mono.Module);

        Assert.Equal(ArenaReadStatus.Ok, result.Status);
        Assert.Equal(new Dictionary<int, int> { [75452] = 2, [75454] = 1 }, result.Cards);
    }

    [Fact]
    public void FallsBackToTheHomeScreenWhenThePantryHasNoInventory()
    {
        var (mono, core, pantry) = ArenaWithPantry();
        RegisterServices(mono, core, pantry, []);
        var wrapperClass = mono.AddClass(core, "", "WrapperController",
            [new("COMMON_WILDCARD_GRPID", 0, Literal: true), new("<Instance>k__BackingField", 0, Static: true), new("<InventoryManager>k__BackingField", 0x28)]);
        var managerCore = mono.AddClass(core, "SharedClientCore.SharedClientCore.Meta.MainNavigation", "InventoryManagerCore",
            [new("_playerCardsVersion", 0x10), new("InventoryServiceWrapper", 0x30)]);
        var managerClass = mono.AddClass(core, "", "InventoryManager", [new("_rotationWarningsSeen", 0x40)], parent: managerCore);

        var manager = mono.New(managerClass);
        mono.Memory.Int64(manager + 0x30, InventoryService(mono, core, mono.NewDictionary(4, 4, (70001, 70001, 4))));
        var wrapper = mono.New(wrapperClass);
        mono.Memory.Int64(wrapper + 0x28, manager);
        mono.SetStatic(wrapperClass, 0, wrapper);

        var result = ArenaInventory.Read(mono.Memory, mono.Module);

        Assert.Equal(ArenaReadStatus.Ok, result.Status);
        Assert.Equal(4, Assert.Single(result.Cards).Value);
    }

    [Fact]
    public void IsNotReadyUntilArenaHasLoadedTheInventory()
    {
        var (mono, core, pantry) = ArenaWithPantry();
        mono.AddClass(core, "", "WrapperController", [new("<Instance>k__BackingField", 0, Static: true)]);
        Assert.Equal(ArenaReadStatus.NotReady, ArenaInventory.Read(mono.Memory, mono.Module).Status);

        RegisterServices(mono, core, pantry, [InventoryService(mono, core, mono.NewDictionary(4, 4))]);
        Assert.Equal(ArenaReadStatus.NotReady, ArenaInventory.Read(mono.Memory, mono.Module).Status);
    }

    [Fact]
    public void IsNotReadyWhileTheRuntimeStarts()
    {
        var mono = new FakeMono();
        mono.SetRootDomain(0);
        Assert.Equal(ArenaReadStatus.NotReady, ArenaInventory.Read(mono.Memory, mono.Module).Status);

        var started = new FakeMono();
        started.AddAssembly("mscorlib");
        Assert.Equal(ArenaReadStatus.NotReady, ArenaInventory.Read(started.Memory, started.Module).Status);
    }

    [Fact]
    public void ReportsAClientItCannotReadInsteadOfGuessing()
    {
        // An Arena update that renamed the classes.
        var renamed = new FakeMono();
        renamed.AddClass(renamed.AddAssembly("Core"), "", "SomethingElse", []);
        var result = ArenaInventory.Read(renamed.Memory, renamed.Module);
        Assert.Equal(ArenaReadStatus.Unreadable, result.Status);
        Assert.NotNull(result.Detail);

        // Not the runtime module at all.
        var garbage = new FakeMono();
        Assert.Equal(ArenaReadStatus.Unreadable, ArenaInventory.Read(garbage.Memory, garbage.Memory.Allocate(0x100)).Status);
    }
}

public class LiveArenaTests
{
    [ArenaRunningFact]
    public void ReadsTheCollectionOfTheRunningClient()
    {
        var result = ArenaCollectionReader.Read();
        Assert.True(result.Status == ArenaReadStatus.Ok, $"{result.Status}: {result.Detail}");
        Assert.NotEmpty(result.Cards);
        Assert.All(result.Cards, card => Assert.True(card.Key > 0 && card.Value > 0));
        // Arena's card database names (nearly) every card it granted.
        Assert.True(result.Names.Count * 10 >= result.Cards.Count * 9, $"{result.Names.Count} names for {result.Cards.Count} cards");
    }
}

/// <summary>A test that needs MTG Arena running on this machine; skipped anywhere else, such as CI.</summary>
public sealed class ArenaRunningFactAttribute : FactAttribute
{
    public ArenaRunningFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "MTG Arena runs on Windows only.";
            return;
        }
        var processes = Process.GetProcessesByName(ArenaCollectionReader.ProcessName);
        foreach (var process in processes) process.Dispose();
        if (processes.Length == 0) Skip = "MTG Arena is not running.";
    }
}
