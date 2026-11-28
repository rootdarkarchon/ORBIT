using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.InventoryLogic;
using Orbit.Core;
using Orbit.Helpers;

namespace Orbit.Looting.WeaponSwap;

/// <summary>
/// The ammo a bot takes along with a weapon it swaps in from a corpse: at least one magazine that fits the weapon
/// (the one with the most rounds), or loose rounds of its caliber when no magazine of the corpse fits. The swap's
/// score counts exactly this reserve plus the weapon's own loaded magazine, so a candidate is never rated on ammo
/// the bot will not own. When the inventory has no free cell for a reserve item, room is made first: a
/// non-essential item moves from the rig or pockets into the backpack, and when that is not enough the cheapest
/// looted item (never meds, grenades, magazines or rounds of a carried weapon, keys, quest items or dogtags) goes
/// back into the corpse, or onto the ground when the corpse has no room either. Every action logs one
/// <c>MAG RESERVE</c> line. After a swap that sent a weapon to the corpse, <see cref="CleanMagazinesAsync"/> tidies
/// the bot's magazines against the weapons it still carries (<c>MAG CLEAN</c> lines).
/// </summary>
internal static class MagazineReserve
{
    private const ItemManipulator.EMoveItemOrder RelocateOrder = ItemManipulator.EMoveItemOrder.TryMerge
        | ItemManipulator.EMoveItemOrder.IgnoreItemParent
        | ItemManipulator.EMoveItemOrder.PrioritizeTargetsOrder;

    // One magazine's worth of rounds when the weapon's own magazine does not say.
    private const int DefaultReserveRounds = 30;
    private const int MaxReserveRoundStacks = 2;
    private const int MaxRoomActions = 2;

    private static readonly EquipmentSlot[] WeaponSlots =
    {
        EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster,
    };

    private static readonly EquipmentSlot[] MoveSourceSlots = { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets };
    private static readonly EquipmentSlot[] DropSourceSlots = { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.Backpack };
    private static readonly EquipmentSlot[] CorpseContainerSlots = { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets };

    private enum RoomKind
    {
        None,
        MoveToBackpack,
        ReturnToCorpse,
        DropOnGround,
    }

    private readonly struct Room(RoomKind kind, Item item)
    {
        public readonly RoomKind Kind = kind;
        public readonly Item Item = item;
    }

    #region Planning

    /// <summary>
    /// The corpse items the reserve wants, in take order, ignoring whether the bot has room for them. Empty when the
    /// bot needs nothing (<paramref name="note"/> says why) or the corpse has nothing that fits.
    /// </summary>
    /// <param name="candidate">The weapon about to be swapped in.</param>
    /// <param name="rootSource">The corpse's equipment.</param>
    /// <param name="inventoryItems">Every item the bot carries now (equipment tree, secure container included).</param>
    /// <param name="note">Why the list is empty; null when it is not.</param>
    internal static List<Item> WantedItems(Weapon candidate, Item rootSource, List<Item> inventoryItems, out string note)
    {
        note = null;
        var wanted = new List<Item>(3);
        var magSlot = candidate.GetMagazineSlot();
        var caliber = candidate.AmmoCaliber;
        var looseOwned = 0;
        foreach (var item in inventoryItems)
        {
            if (item is Magazine owned)
            {
                // A magazine seated in one of the bot's weapons is not a spare.
                if (owned.Count > 0 && FitsSlot(magSlot, owned) && owned.Parent?.Container?.ParentItem is not Weapon)
                {
                    note = $"the bot already carries a loaded spare magazine ({Describe(owned)})";
                    return wanted;
                }
            }
            else if (item is Ammo ammo && IsLoose(ammo) && SameCaliber(ammo, caliber))
            {
                looseOwned += ammo.StackObjectsCount;
            }
        }

        Magazine bestMagazine = null;
        var looseStacks = new List<Ammo>();
        foreach (var item in WeaponScorer.Walk(rootSource))
        {
            if (ReferenceEquals(item, candidate) || IsInside(item, candidate)) continue;
            if (item is Magazine magazine)
            {
                // Magazines the game does not let a raid detach stay on their weapon.
                if (!FitsSlot(magSlot, magazine) || !magazine.RaidModdable) continue;
                if (bestMagazine == null || magazine.Count > bestMagazine.Count) bestMagazine = magazine;
            }
            else if (item is Ammo ammo && IsLoose(ammo) && SameCaliber(ammo, caliber))
            {
                looseStacks.Add(ammo);
            }
        }

        if (bestMagazine != null) wanted.Add(bestMagazine);

        var magazineCapacity = candidate.GetCurrentMagazine()?.MaxCount ?? 0;
        var targetRounds = magazineCapacity > 0 ? magazineCapacity : DefaultReserveRounds;
        var needRounds = (bestMagazine == null || bestMagazine.Count == 0) && looseOwned < targetRounds;
        if (needRounds)
        {
            looseStacks.Sort(CompareRoundsBestFirst);
            var planned = looseOwned;
            for (var i = 0; i < looseStacks.Count && i < MaxReserveRoundStacks && planned < targetRounds; i++)
            {
                wanted.Add(looseStacks[i]);
                planned += looseStacks[i].StackObjectsCount;
            }
        }

        if (wanted.Count == 0)
        {
            note = bestMagazine == null && looseOwned >= targetRounds
                ? $"no magazine of the corpse fits, and the bot already carries {looseOwned} loose {caliber} rounds"
                : $"nothing on the corpse fits: no magazine for the weapon and no loose {caliber} rounds";
        }
        return wanted;
    }

    /// <summary>
    /// The part of <see cref="WantedItems"/> the bot can really take: items that fit its inventory now or after room
    /// is made (a dry run, nothing moves). This is the ammo a swap candidate's score may count besides its own
    /// loaded magazine.
    /// </summary>
    internal static List<Item> ReachableItems(BotOwner bot, Weapon candidate, Item rootSource, List<Item> inventoryItems, ISet<string> lootedIds)
    {
        var wanted = WantedItems(candidate, rootSource, inventoryItems, out _);
        if (wanted.Count == 0) return wanted;
        var carried = CarriedWeapons(bot, candidate);
        var reachable = new List<Item>(wanted.Count);
        foreach (var item in wanted)
        {
            if (FitsNow(bot, item) || FindRoom(bot, item, carried, lootedIds, rootSource, true, null).Kind != RoomKind.None)
                reachable.Add(item);
        }
        return reachable;
    }

    #endregion

    #region Taking

    /// <summary>
    /// Takes the reserve for <paramref name="candidate"/> from <paramref name="rootSource"/> into the bot, making room
    /// when needed. Runs before the weapon swap, so the bot's weapons and hands are untouched. Each outcome is one
    /// <c>MAG RESERVE</c> line; a refusal never blocks the swap.
    /// </summary>
    /// <param name="lootedIds">Ids of the items this bot looted; only those may be dropped to make room.</param>
    /// <param name="dormant">A sleeping bot never drops onto the ground (its body is inactive).</param>
    internal static async Task TakeAsync(BotOwner bot, Weapon candidate, Item rootSource, ISet<string> lootedIds, bool dormant, CancellationToken ct)
    {
        LootActorGuard.RequireOrbitOwned(bot, ct);
        if (!ServerConfig.Loot.ReserveMagazineOnSwap || candidate == null) return;
        var nick = bot.Profile?.Nickname ?? "(no-nick)";
        var weaponName = candidate.LocalizedName();
        var wanted = WantedItems(candidate, rootSource, WeaponSwapper.CollectBotInventoryAmmoPool(bot), out var note);
        if (wanted.Count == 0)
        {
            Log.Always($"MAG RESERVE({nick}): {weaponName}: nothing to take, {note}");
            return;
        }
        var carried = CarriedWeapons(bot, candidate);
        foreach (var item in wanted)
        {
            ct.ThrowIfCancellationRequested();
            await TakeOneAsync(bot, item, weaponName, carried, lootedIds, rootSource, dormant, nick, ct);
        }
    }

    private static async Task TakeOneAsync(BotOwner bot, Item item, string weaponName, List<Weapon> carried,
        ISet<string> lootedIds, Item corpseRoot, bool dormant, string nick, CancellationToken ct)
    {
        var ic = bot.GetPlayer?.InventoryController;
        if (ic == null) return;
        var name = Describe(item);
        var tried = new HashSet<string>();
        string roomLog = null;
        for (var action = 0; action <= MaxRoomActions; action++)
        {
            LootActorGuard.RequireOrbitOwned(bot, ct);
            var place = FindPlaceInBot(bot, ic, item);
            if (place.Succeeded)
            {
                var taken = await WeaponSwapper.RunGuardedTransactionAsync(bot, place, $"MagReserve({name})", nick, ct);
                Log.Always(taken
                    ? $"MAG RESERVE({nick}): took {name} for {weaponName}{roomLog}"
                    : $"MAG RESERVE({nick}): refused {name} for {weaponName}, the transaction failed{roomLog}");
                return;
            }
            if (action == MaxRoomActions) break;

            var room = FindRoom(bot, item, carried, lootedIds, corpseRoot, !dormant, tried);
            if (room.Kind == RoomKind.None)
            {
                Log.Always($"MAG RESERVE({nick}): refused {name} for {weaponName}, no room and nothing to move or drop{roomLog}");
                return;
            }
            tried.Add(room.Item.Id);
            var done = await MakeRoomAsync(bot, ic, room, corpseRoot, nick, ct);
            if (done != null) roomLog += done;
        }
        Log.Always($"MAG RESERVE({nick}): refused {name} for {weaponName}, still no room after making room{roomLog}");
    }

    /// <summary>
    /// Performs one room-making action. Returns the log fragment describing what was done, or null when the
    /// transaction failed (the caller tries the next candidate).
    /// </summary>
    private static async Task<string> MakeRoomAsync(BotOwner bot, InventoryController ic, Room room, Item corpseRoot, string nick, CancellationToken ct)
    {
        var moved = room.Item;
        var movedName = $"{moved.LocalizedName()} ({ItemPriceLookup.GetPrice(moved):N0}₽)";
        switch (room.Kind)
        {
            case RoomKind.MoveToBackpack:
            {
                var from = moved.Parent?.Container?.ParentItem?.LocalizedName() ?? "?";
                var backpack = Equipment(bot)?.GetSlot(EquipmentSlot.Backpack)?.ContainedItem as CompoundItem;
                var place = ItemManipulator.QuickFindAppropriatePlace(moved, ic, new[] { backpack }, RelocateOrder, true);
                if (!place.Succeeded) return null;
                var ok = await WeaponSwapper.RunGuardedTransactionAsync(bot, place, $"MagReserveRoom({moved.LocalizedName()})", nick, ct);
                return ok ? $"; made room by moving {movedName} from {from} to the backpack" : null;
            }
            case RoomKind.ReturnToCorpse:
            {
                var place = ItemManipulator.QuickFindAppropriatePlace(moved, ic, CorpseContainers(corpseRoot), RelocateOrder, true);
                if (!place.Succeeded) return null;
                var ok = await WeaponSwapper.RunGuardedTransactionAsync(bot, place, $"MagReserveRoom({moved.LocalizedName()})", nick, ct);
                return ok ? $"; made room by returning looted {movedName} to the corpse" : null;
            }
            default:
            {
                var ok = await ThrowAsync(bot, ic, moved, ct);
                return ok ? $"; made room by dropping looted {movedName} on the ground" : null;
            }
        }
    }

    /// <summary>
    /// Throws <paramref name="item"/> onto the ground with the same native inventory operation the no-backpack
    /// exfil drop uses, and waits for its callback.
    /// </summary>
    private static async Task<bool> ThrowAsync(BotOwner bot, InventoryController ic, Item item, CancellationToken ct)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            ic.ThrowItem(item, false, result => done.TrySetResult(result.Succeed));
        }
        catch (System.Exception e)
        {
            Log.Warning($"MAG RESERVE: throwing {item.LocalizedName()} threw {e.Message}");
            return false;
        }
        var finished = await Task.WhenAny(done.Task, Task.Delay(WeaponSwapper.NetworkTransactionTimeoutMs, ct));
        LootActorGuard.RequireOrbitOwned(bot, ct);
        if (finished != done.Task || !done.Task.Result) return false;
        Singleton<BotRoster>.Instance?.GetAgent(bot)?.LootHandler?.ReportInventoryProgress(ct);
        await Task.Delay(WeaponSwapper.PostTransactionSettleMs, ct);
        LootActorGuard.RequireOrbitOwned(bot, ct);
        return true;
    }

    #endregion

    #region Room

    /// <summary>
    /// Picks the cheapest way to free a spot for <paramref name="item"/> (which does not fit now): the smallest
    /// non-essential item of the rig or pockets that the backpack can take, else the lowest-value looted item that
    /// the corpse (or, awake, the ground) can take. A candidate must cover the footprint of <paramref name="item"/>,
    /// so the freed cells fit it. Candidates in <paramref name="tried"/> are skipped. No side effects.
    /// </summary>
    private static Room FindRoom(BotOwner bot, Item item, List<Weapon> carried, ISet<string> lootedIds,
        Item corpseRoot, bool allowGround, ISet<string> tried)
    {
        var ic = bot.GetPlayer?.InventoryController;
        var equipment = Equipment(bot);
        if (ic == null || equipment == null) return default;

        if (equipment.GetSlot(EquipmentSlot.Backpack)?.ContainedItem is CompoundItem backpack)
        {
            var movable = new List<Item>();
            foreach (var candidate in GridItems(equipment, MoveSourceSlots))
            {
                if (tried != null && tried.Contains(candidate.Id)) continue;
                if (Covers(candidate, item) && !IsEssential(candidate, carried)) movable.Add(candidate);
            }
            // Smallest footprint first, then the cheaper one: the least disruptive item that frees enough.
            movable.Sort((a, b) =>
            {
                var area = (a.Width * a.Height).CompareTo(b.Width * b.Height);
                return area != 0 ? area : ItemPriceLookup.GetPrice(a).CompareTo(ItemPriceLookup.GetPrice(b));
            });
            foreach (var candidate in movable)
            {
                var place = ItemManipulator.QuickFindAppropriatePlace(candidate, ic, new[] { backpack }, RelocateOrder, true);
                if (place.Succeeded) return new Room(RoomKind.MoveToBackpack, candidate);
            }
        }

        if (lootedIds == null || lootedIds.Count == 0) return default;
        var droppable = new List<Item>();
        foreach (var candidate in GridItems(equipment, DropSourceSlots))
        {
            if (tried != null && tried.Contains(candidate.Id)) continue;
            if (lootedIds.Contains(candidate.Id) && Covers(candidate, item) && !IsEssential(candidate, carried)) droppable.Add(candidate);
        }
        droppable.Sort((a, b) => ItemPriceLookup.GetPrice(a).CompareTo(ItemPriceLookup.GetPrice(b)));
        var corpseContainers = CorpseContainers(corpseRoot);
        foreach (var candidate in droppable)
        {
            if (corpseContainers.Count > 0
                && ItemManipulator.QuickFindAppropriatePlace(candidate, ic, corpseContainers, RelocateOrder, true).Succeeded)
                return new Room(RoomKind.ReturnToCorpse, candidate);
            if (allowGround) return new Room(RoomKind.DropOnGround, candidate);
        }
        return default;
    }

    /// <summary>True when <paramref name="item"/> has a free spot in the bot's inventory right now.</summary>
    private static bool FitsNow(BotOwner bot, Item item)
    {
        var ic = bot.GetPlayer?.InventoryController;
        return ic != null && FindPlaceInBot(bot, ic, item).Succeeded;
    }

    private static OperationResult<IItemOperationResult> FindPlaceInBot(BotOwner bot, InventoryController ic, Item item)
        => ItemManipulator.QuickFindAppropriatePlace(item, ic, new[] { Equipment(bot) }, ItemManipulator.EMoveItemOrder.PickUp, true);

    /// <summary>
    /// What the bot must keep: a magazine or rounds of a carried weapon, meds, grenades, keys and keycards, quest
    /// items and dogtags. An item holding one of those counts as essential too.
    /// </summary>
    private static bool IsEssential(Item item, List<Weapon> carried)
    {
        foreach (var part in item.GetAllItems())
        {
            if (part is Meds || part is ThrowWeap || part.QuestItem) return true;
            if (part.GetItemComponent<KeyComponent>() != null || part.GetItemComponent<DogtagComponent>() != null) return true;
            if (part is Magazine magazine)
            {
                foreach (var weapon in carried)
                    if (FitsSlot(weapon.GetMagazineSlot(), magazine)) return true;
            }
            else if (part is Ammo ammo)
            {
                foreach (var weapon in carried)
                    if (SameCaliber(ammo, weapon.AmmoCaliber)) return true;
            }
        }
        return false;
    }

    /// <summary>The bot's weapons after the swap's room is needed: every weapon in its slots plus the candidate.</summary>
    private static List<Weapon> CarriedWeapons(BotOwner bot, Weapon candidate)
    {
        var carried = new List<Weapon> { candidate };
        var equipment = Equipment(bot);
        if (equipment == null) return carried;
        foreach (var slotKind in WeaponSlots)
            if (equipment.GetSlot(slotKind)?.ContainedItem is Weapon weapon && !carried.Contains(weapon)) carried.Add(weapon);
        return carried;
    }

    private static IEnumerable<Item> GridItems(InventoryEquipment equipment, EquipmentSlot[] slots)
    {
        foreach (var slotKind in slots)
        {
            if (equipment.GetSlot(slotKind)?.ContainedItem is not CompoundItem container || container.Grids == null) continue;
            foreach (var grid in container.Grids)
            {
                if (grid?.Items == null) continue;
                foreach (var child in grid.Items)
                    if (child != null) yield return child;
            }
        }
    }

    private static List<CompoundItem> CorpseContainers(Item corpseRoot)
    {
        var containers = new List<CompoundItem>(3);
        if (corpseRoot is not InventoryEquipment equipment) return containers;
        foreach (var slotKind in CorpseContainerSlots)
            if (equipment.GetSlot(slotKind)?.ContainedItem is CompoundItem container) containers.Add(container);
        return containers;
    }

    private static InventoryEquipment Equipment(BotOwner bot) => bot.GetPlayer?.Inventory?.Equipment;

    /// <summary>True when <paramref name="freed"/> leaves a rectangle at least as large as <paramref name="item"/>, either way up.</summary>
    private static bool Covers(Item freed, Item item)
        => (freed.Width >= item.Width && freed.Height >= item.Height)
        || (freed.Width >= item.Height && freed.Height >= item.Width);

    #endregion

    #region Cleaning

    /// <summary>
    /// After a swap that sent a weapon of the bot to the corpse: tidies the bot's own magazines (rig, pockets and
    /// backpack; the secure container is left alone) against the weapons it carries now.
    /// <list type="number">
    /// <item>A magazine no carried weapon accepts: the rounds a carried weapon chambers are unloaded into the
    /// inventory as loose ammo (when there is room), then the magazine is dropped.</item>
    /// <item>A magazine a carried weapon accepts, holding rounds no weapon that accepts it can chamber: those
    /// rounds are unloaded, kept as loose ammo when another carried weapon chambers them, dropped otherwise. The
    /// empty magazine stays.</item>
    /// <item>A magazine with mixed rounds: only the rounds that do not fit are unloaded.</item>
    /// </list>
    /// Unloading is the game's own unload: <c>InventoryController.UnloadAmmoInstantly</c> takes the top cartridge
    /// stack (it must be an <c>Ammo</c>, else AmmoContainerIsEmptyError), finds a place with
    /// <c>ItemManipulator.QuickFindAppropriatePlace(ammo, controller, [Equipment], EMoveItemOrder.UnloadAmmo, simulate: true)</c>
    /// (no place ends the unload with that error) and runs the move through <c>TryRunNetworkTransaction</c>, once per
    /// stack. Here that same place-and-transaction pair runs per selected stack, so only the stacks that do not fit
    /// are touched, and each one goes through the swapper's guarded transaction (timeout, settle delay).
    /// </summary>
    /// <param name="corpseRoot">The corpse's equipment; a sleeping bot returns what it discards there.</param>
    /// <param name="dormant">A sleeping bot never throws onto the ground (its body is inactive).</param>
    internal static async Task CleanMagazinesAsync(BotOwner bot, Item corpseRoot, bool dormant, CancellationToken ct)
    {
        LootActorGuard.RequireOrbitOwned(bot, ct);
        if (!ServerConfig.Loot.CleanMagazinesOnSwap) return;
        var ic = bot.GetPlayer?.InventoryController;
        var equipment = Equipment(bot);
        if (ic == null || equipment == null) return;
        var nick = bot.Profile?.Nickname ?? "(no-nick)";

        var carried = new List<Weapon>(3);
        foreach (var slotKind in WeaponSlots)
            if (equipment.GetSlot(slotKind)?.ContainedItem is Weapon weapon) carried.Add(weapon);
        if (carried.Count == 0) return;

        var magazines = new List<Magazine>();
        foreach (var item in GridItems(equipment, DropSourceSlots))
            if (item is Magazine magazine) magazines.Add(magazine);
        foreach (var magazine in magazines)
        {
            ct.ThrowIfCancellationRequested();
            if (magazine.Parent == null) continue;
            await CleanOneAsync(bot, ic, magazine, carried, corpseRoot, dormant, nick, ct);
        }
    }

    private static async Task CleanOneAsync(BotOwner bot, InventoryController ic, Magazine magazine, List<Weapon> carried,
        Item corpseRoot, bool dormant, string nick, CancellationToken ct)
    {
        var acceptors = carried.FindAll(weapon => FitsSlot(weapon.GetMagazineSlot(), magazine));
        var stacks = new List<Ammo>();
        if (magazine.Cartridges?.Items != null)
            foreach (var round in magazine.Cartridges.Items)
                if (round is Ammo ammo) stacks.Add(ammo);
        var description = Describe(magazine);

        string unloaded = null, dropped = null, stuck = null;
        foreach (var stack in stacks)
        {
            if (acceptors.Count > 0 && Chambers(acceptors, stack)) continue;
            var keep = Chambers(carried, stack);
            // No carried weapon takes the magazine and none chambers these rounds: they leave with the magazine.
            if (!keep && acceptors.Count == 0) continue;
            LootActorGuard.RequireOrbitOwned(bot, ct);
            var label = $"{stack.StackObjectsCount}x {stack.LocalizedName()}";
            var done = keep
                ? await UnloadStackAsync(bot, ic, stack, nick, ct)
                : await DiscardAsync(bot, ic, stack, corpseRoot, dormant, nick, ct);
            if (!done) stuck += $"{(stuck == null ? "" : ", ")}{label}";
            else if (keep) unloaded += $"{(unloaded == null ? "" : ", ")}{label}";
            else dropped += $"{(dropped == null ? "" : ", ")}{label}";
        }

        var magazineDropped = false;
        if (acceptors.Count == 0)
        {
            LootActorGuard.RequireOrbitOwned(bot, ct);
            magazineDropped = await DiscardAsync(bot, ic, magazine, corpseRoot, dormant, nick, ct);
        }

        if (unloaded == null && dropped == null && stuck == null && acceptors.Count > 0) return;
        var reason = acceptors.Count == 0 ? "no carried weapon accepts it" : "it holds rounds no weapon that accepts it chambers";
        var outcome = (unloaded != null ? $"; unloaded {unloaded} as loose rounds" : "")
            + (dropped != null ? $"; dropped rounds {dropped}" : "")
            + (stuck != null ? $"; could not move {stuck} (no room or refused)" : "")
            + (acceptors.Count == 0 ? (magazineDropped ? "; dropped the magazine" : "; could not drop the magazine") : "; the magazine stays");
        Log.Always($"MAG CLEAN({nick}): {description}: {reason}{outcome}");
    }

    /// <summary>Moves a cartridge stack out of its magazine into the bot's inventory, the way the game's unload does.</summary>
    private static async Task<bool> UnloadStackAsync(BotOwner bot, InventoryController ic, Ammo stack, string nick, CancellationToken ct)
    {
        var place = ItemManipulator.QuickFindAppropriatePlace(stack, ic, new[] { Equipment(bot) }, ItemManipulator.EMoveItemOrder.UnloadAmmo, true);
        if (!place.Succeeded) return false;
        return await WeaponSwapper.RunGuardedTransactionAsync(bot, place, $"MagClean(unload {stack.LocalizedName()})", nick, ct);
    }

    /// <summary>Throws <paramref name="item"/> onto the ground; a sleeping bot returns it to the corpse instead.</summary>
    private static async Task<bool> DiscardAsync(BotOwner bot, InventoryController ic, Item item, Item corpseRoot, bool dormant, string nick, CancellationToken ct)
    {
        if (!dormant) return await ThrowAsync(bot, ic, item, ct);
        var containers = CorpseContainers(corpseRoot);
        if (containers.Count == 0) return false;
        var place = ItemManipulator.QuickFindAppropriatePlace(item, ic, containers, RelocateOrder, true);
        if (!place.Succeeded) return false;
        return await WeaponSwapper.RunGuardedTransactionAsync(bot, place, $"MagClean(return {item.LocalizedName()})", nick, ct);
    }

    private static bool Chambers(List<Weapon> weapons, Ammo ammo)
    {
        foreach (var weapon in weapons)
        {
            var chambers = weapon.Chambers;
            if (chambers == null || chambers.Length == 0)
            {
                if (SameCaliber(ammo, weapon.AmmoCaliber)) return true;
                continue;
            }
            foreach (var chamber in chambers)
            {
                try { if (chamber != null && chamber.CheckCompatibility(ammo)) return true; }
                catch { /* BSG's filter probe can throw; no fit then */ }
            }
        }
        return false;
    }

    #endregion

    #region Item tests

    private static bool FitsSlot(Slot magSlot, Magazine magazine)
    {
        if (magSlot == null) return false;
        try { return magSlot.CheckCompatibility(magazine); }
        catch { return false; } // BSG's filter probe can throw; no fit then
    }

    private static bool SameCaliber(Ammo ammo, string caliber)
        => !string.IsNullOrEmpty(caliber) && string.Equals(ammo.Caliber, caliber, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Rounds lying in a grid (a box, a pouch), as opposed to cartridges in a magazine or a chamber.</summary>
    private static bool IsLoose(Ammo ammo) => ammo.Parent?.Container is Grid;

    private static bool IsInside(Item item, Item ancestor)
    {
        var address = item.CurrentAddress;
        // BSG's InventoryEquipment loops back on itself as a root, so the walk is bounded.
        for (var depth = 0; address != null && depth < 32; depth++)
        {
            var parent = address.Container?.ParentItem;
            if (parent == null) return false;
            if (ReferenceEquals(parent, ancestor)) return true;
            address = parent.CurrentAddress;
        }
        return false;
    }

    private static int CompareRoundsBestFirst(Ammo a, Ammo b)
    {
        var pen = b.PenetrationPower.CompareTo(a.PenetrationPower);
        return pen != 0 ? pen : b.StackObjectsCount.CompareTo(a.StackObjectsCount);
    }

    private static string Describe(Item item) => item switch
    {
        Magazine magazine => $"{magazine.LocalizedName()} ({magazine.Count}/{magazine.MaxCount} rounds)",
        Ammo ammo => $"{ammo.LocalizedName()} x{ammo.StackObjectsCount}",
        _ => item.LocalizedName(),
    };

    #endregion
}
