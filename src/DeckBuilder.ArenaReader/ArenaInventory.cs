using DeckBuilder.ArenaReader.Mono;

namespace DeckBuilder.ArenaReader;

/// <summary>
/// Where the Arena client keeps the collection: its inventory service (AwsInventoryServiceWrapper in Arena's
/// SharedClientCore.dll) holds it as <c>Dictionary&lt;uint, int&gt; Cards</c>, Arena card id (grpId) → copies.
/// </summary>
internal static class ArenaInventory
{
    private const string CoreAssembly = "Core";
    private const string CardsField = "<Cards>k__BackingField";
    private const string InventoryServiceSuffix = "InventoryServiceWrapper";

    public static ArenaReadResult Read(IProcessMemory process, long monoModule)
    {
        try
        {
            var mono = MonoRuntime.Attach(process, monoModule);
            if (mono is null) return NotReady("Arena's runtime is starting.");
            var core = mono.FindImage(CoreAssembly);
            if (core == 0) return NotReady("Arena's code is not loaded yet.");

            var pantry = mono.FindClass(core, "Wizards.Mtga", "Pantry");
            var cards = pantry == 0 ? 0 : FromPantry(mono, pantry);
            if (cards == 0)
            {
                var wrapper = mono.FindClass(core, "", "WrapperController");
                if (pantry == 0 && wrapper == 0)
                    return ArenaReadResult.Failed(ArenaReadStatus.Unreadable, "Arena's inventory classes were not found; an Arena update may have changed them.");
                if (wrapper != 0) cards = FromWrapper(mono, wrapper);
            }
            if (cards == 0) return NotReady("Arena has not loaded the inventory yet.");

            var collection = mono.ReadInt32Dictionary(cards).Where(c => c.Key > 0 && c.Value > 0).ToDictionary();
            return collection.Count == 0 ? NotReady("Arena has not loaded the collection yet.") : new ArenaReadResult(ArenaReadStatus.Ok, collection);
        }
        catch (MonoReadException e)
        {
            return ArenaReadResult.Failed(ArenaReadStatus.Unreadable, e.Message);
        }
    }

    /// <summary>
    /// Wizards.Mtga.Pantry.instance is Arena's service registry: containers per scope (_containers), each holding
    /// service objects (_references). The inventory service is registered in the environment scope, which stays
    /// loaded during matches.
    /// </summary>
    private static long FromPantry(MonoRuntime mono, long pantryClass)
    {
        var pantry = mono.StaticReference(pantryClass, "instance");
        if (pantry == 0) return 0;
        foreach (var container in mono.ReadReferenceValues(mono.Reference(pantry, "_containers")))
        {
            var references = mono.Reference(container, "_references");
            if (references == 0) continue;
            foreach (var service in mono.ReadReferenceValues(references))
            {
                if (mono.NameOfClass(mono.ClassOf(service)).EndsWith(InventoryServiceSuffix, StringComparison.Ordinal)
                    && mono.TryReference(service, CardsField, out var cards) && cards != 0)
                    return cards;
            }
        }
        return 0;
    }

    /// <summary>WrapperController.Instance.InventoryManager.InventoryServiceWrapper, set while the home screen is loaded.</summary>
    private static long FromWrapper(MonoRuntime mono, long wrapperClass)
    {
        var wrapper = mono.StaticReference(wrapperClass, "<Instance>k__BackingField");
        if (wrapper == 0) return 0;
        var inventoryManager = mono.Reference(wrapper, "<InventoryManager>k__BackingField");
        if (inventoryManager == 0) return 0;
        var service = mono.Reference(inventoryManager, "InventoryServiceWrapper");
        return service != 0 && mono.TryReference(service, CardsField, out var cards) ? cards : 0;
    }

    private static ArenaReadResult NotReady(string detail) => ArenaReadResult.Failed(ArenaReadStatus.NotReady, detail);
}
