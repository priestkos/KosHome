using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KosHome.Apps.InventorySearchBar.Core;

namespace KosHome.Apps.InventorySearchBar;

/// <summary>The game's inventory windows: which are open, what each shows where, and the dimming of the slots that do
/// not match. Every pointer is looked up by name in the frame it is used and never kept: a cached addon pointer is
/// stale once the game tears its UI down (the old plugin crashed at game exit that way).</summary>
internal sealed unsafe class Bags(IGameGui gameGui, Func<uint, ItemFacts?> facts)
{
    private const byte Lit = 100;
    private const byte Dim = 20;
    private const byte TabLit = 250;
    private const byte TabPlain = 100;

    internal enum Kind { Inventory, InventoryLarge, InventoryExpansion, Saddlebag, Saddlebag2, Retainer, RetainerLarge, Armoury }

    /// <summary>One open inventory window this frame. Matches is -1 while the game is still sorting that bag.</summary>
    internal readonly record struct Open(Kind Kind, string Label, nint Address, bool Focused, int Matches);

    private static readonly (Kind Kind, string Addon, string Label)[] Windows =
    [
        (Kind.Inventory, "Inventory", "Inventory"),
        (Kind.InventoryLarge, "InventoryLarge", "Inventory (open all)"),
        (Kind.InventoryExpansion, "InventoryExpansion", "Inventory (all four)"),
        (Kind.Saddlebag, "InventoryBuddy", "Saddlebag"),
        (Kind.Saddlebag2, "InventoryBuddy2", "Saddlebag"),
        (Kind.Retainer, "InventoryRetainer", "Retainer"),
        (Kind.RetainerLarge, "InventoryRetainerLarge", "Retainer (open all)"),
        (Kind.Armoury, "ArmouryBoard", "Armoury chest"),
    ];

    /// <summary>The original plugin's tab-node layout for the armoury: node index -> the bag that tab shows.</summary>
    private static readonly (int Node, InventoryType Bag)[] ArmouryTabs =
    [
        (120, InventoryType.ArmoryMainHand), (119, InventoryType.ArmoryHead), (118, InventoryType.ArmoryBody),
        (117, InventoryType.ArmoryHands), (116, InventoryType.ArmoryLegs), (115, InventoryType.ArmoryFeets),
        (114, InventoryType.ArmoryOffHand), (113, InventoryType.ArmoryEar), (112, InventoryType.ArmoryNeck),
        (111, InventoryType.ArmoryWrist), (110, InventoryType.ArmoryRings), (109, InventoryType.ArmorySoulCrystal),
    ];

    /// <summary>Windows we dimmed and have not put back yet. Only these are ever reset, so with no search running we
    /// write nothing at all and cannot fight another plugin's highlighting.</summary>
    private readonly HashSet<Kind> painted = [];

    /// <summary>Finds the open windows and, with a query, dims what does not match in each; without one, restores any
    /// window still dimmed. Returns the open windows in a fixed order.</summary>
    public List<Open> Update(SearchQuery? query, bool lightTabs)
    {
        var open = new List<Open>();
        foreach (var (kind, addon, label) in Windows)
        {
            var unit = gameGui.GetAddonByName<AtkUnitBase>(addon, 1);
            var visible = unit != null && unit->IsVisible;
            if (!visible || query is null)
            {
                if (painted.Remove(kind))
                    Reset(kind, unit);
                if (visible)
                    open.Add(new Open(kind, label, (nint)unit, IsFocused(unit), 0));
                continue;
            }

            var matches = Paint(kind, unit, query, lightTabs);
            if (matches >= 0)
                painted.Add(kind);
            open.Add(new Open(kind, label, (nint)unit, IsFocused(unit), matches));
        }

        return open;
    }

    /// <summary>Puts every slot and tab we dimmed back to normal brightness.</summary>
    public void ResetAll()
    {
        foreach (var (kind, addon, _) in Windows)
            if (painted.Remove(kind))
                Reset(kind, gameGui.GetAddonByName<AtkUnitBase>(addon, 1));
    }

    // ---- reading the bags ----

    /// <summary>Display slot d of a bag shows the item stored at sorter entry d (container InventoryType + Page, slot
    /// Slot). Null while the game is sorting it (SortFunctionIndex is -1 when idle).</summary>
    private HitMap? Map(ItemOrderModuleSorter* sorter, int perGrid, SearchQuery query)
    {
        var inventory = InventoryManager.Instance();
        if (sorter == null || inventory == null || sorter->SortFunctionIndex != -1)
            return null;

        var s = (nint)sorter;
        var im = (nint)inventory;
        return HitMap.Build((int)sorter->Items.LongCount, perGrid, d => ItemAt((ItemOrderModuleSorter*)s, (InventoryManager*)im, d), query);
    }

    private ItemFacts? ItemAt(ItemOrderModuleSorter* sorter, InventoryManager* inventory, int d)
    {
        var entry = sorter->Items[d].Value;
        if (entry == null)
            return null;
        var container = inventory->GetInventoryContainer((InventoryType)((int)sorter->InventoryType + entry->Page));
        if (container == null || !container->IsLoaded)
            return null;
        var slot = container->GetInventorySlot(entry->Slot);
        if (slot == null)
            return null;
        var id = slot->GetBaseItemId();
        return id == 0 ? null : facts(id);
    }

    private static ItemOrderModule* Orders() => ItemOrderModule.Instance();

    // ---- painting, per window ----

    /// <returns>Matches in the bag(s) this window shows, or -1 when nothing was painted this frame.</returns>
    private int Paint(Kind kind, AtkUnitBase* unit, SearchQuery query, bool lightTabs)
    {
        var orders = Orders();
        if (orders == null)
            return -1;

        switch (kind)
        {
            case Kind.Inventory:
            {
                var map = Map(orders->InventorySorter, 35, query);
                if (map is null) return -1;
                var tab = ((AddonInventory*)unit)->TabIndex;
                PaintGrid(FirstGrid("InventoryGrid", $"InventoryGrid{tab}"), map, tab);
                for (var i = 0; i < 4; i++)
                    SetTab(NodeAt(unit, 15 - i), lightTabs && map.TabHasHit(i, 1));
                return map.Matches;
            }
            case Kind.InventoryLarge:
            {
                var map = Map(orders->InventorySorter, 35, query);
                if (map is null) return -1;
                var tab = ((AddonInventoryLarge*)unit)->TabIndex;
                for (var k = 0; k < 2; k++)
                {
                    var page = tab * 2 + k;
                    PaintGrid(FirstGrid($"InventoryGrid{page}", $"InventoryGrid{k}"), map, page);
                }
                SetTab(NodeAt(unit, 70), lightTabs && map.TabHasHit(0, 2));
                SetTab(NodeAt(unit, 69), lightTabs && map.TabHasHit(2, 2));
                return map.Matches;
            }
            case Kind.InventoryExpansion:
            {
                var map = Map(orders->InventorySorter, 35, query);
                if (map is null) return -1;
                for (var page = 0; page < 4; page++)
                    PaintGrid(VisibleGrid($"InventoryGrid{page}E"), map, page);
                return map.Matches;
            }
            case Kind.Saddlebag:
            case Kind.Saddlebag2:
            {
                var buddy = (AddonInventoryBuddy*)unit;
                var plain = Map(orders->SaddleBagSorter, 35, query);
                var premium = Map(orders->PremiumSaddleBagSorter, 35, query);
                var shown = buddy->TabIndex == 1 ? premium : plain;
                if (shown is null) return -1;
                PaintSlots(buddy->Slots, shown, 70);
                if (buddy->Tabs.Length >= 2)
                {
                    SetTab(Owner(buddy->Tabs[0].Value), lightTabs && plain is { Matches: > 0 });
                    SetTab(Owner(buddy->Tabs[1].Value), lightTabs && premium is { Matches: > 0 });
                }
                return (plain?.Matches ?? 0) + (premium?.Matches ?? 0);
            }
            case Kind.Retainer:
            {
                var map = Map(orders->GetActiveRetainerSorter(), 35, query);
                if (map is null) return -1;
                var tab = ((AddonInventoryRetainer*)unit)->TabIndex;
                PaintGrid(VisibleGrid("RetainerGrid"), map, tab);
                for (var i = 0; i < 5; i++)
                    SetTab(NodeAt(unit, 13 - i), lightTabs && map.TabHasHit(i, 1));
                return map.Matches;
            }
            case Kind.RetainerLarge:
            {
                var map = Map(orders->GetActiveRetainerSorter(), 35, query);
                if (map is null) return -1;
                var tab = ((AddonInventoryRetainerLarge*)unit)->TabIndex;
                for (var page = tab * 2; page < Math.Min(tab * 2 + 2, 5); page++)
                    PaintGrid(VisibleGrid($"RetainerGrid{page}"), map, page);
                for (var i = 0; i < 3; i++)
                    SetTab(NodeAt(unit, 67 - i), lightTabs && map.TabHasHit(i * 2, 2));
                return map.Matches;
            }
            case Kind.Armoury:
            {
                var sorter = ArmourySorter(orders, unit);
                var map = Map(sorter, 50, query);
                if (map is null) return -1;
                PaintSlots(((AddonArmouryBoard*)unit)->Slots, map, 50);
                return map.Matches;
            }
            default:
                return -1;
        }
    }

    /// <summary>The armoury bag on screen: the lit tab's bag by the original layout, else the addon's TabIndex.</summary>
    private static ItemOrderModuleSorter* ArmourySorter(ItemOrderModule* orders, AtkUnitBase* unit)
    {
        var sorters = orders->ArmourySorter;
        foreach (var (node, bag) in ArmouryTabs)
        {
            if (!SmallTabSelected(NodeAt(unit, node)))
                continue;
            foreach (var p in sorters)
                if (p.Value != null && p.Value->InventoryType == bag)
                    return p.Value;
        }

        var tab = ((AddonArmouryBoard*)unit)->TabIndex;
        return tab >= 0 && tab < sorters.Length ? sorters[tab].Value : null;
    }

    private void Reset(Kind kind, AtkUnitBase* unit)
    {
        switch (kind)
        {
            case Kind.Inventory:
                ResetGrid("InventoryGrid");
                for (var p = 0; p < 4; p++) ResetGrid($"InventoryGrid{p}");
                if (unit != null) for (var i = 0; i < 4; i++) SetTab(NodeAt(unit, 15 - i), false);
                break;
            case Kind.InventoryLarge:
                for (var p = 0; p < 4; p++) ResetGrid($"InventoryGrid{p}");
                if (unit != null) { SetTab(NodeAt(unit, 70), false); SetTab(NodeAt(unit, 69), false); }
                break;
            case Kind.InventoryExpansion:
                for (var p = 0; p < 4; p++) ResetGrid($"InventoryGrid{p}E");
                break;
            case Kind.Saddlebag:
            case Kind.Saddlebag2:
                if (unit == null) break;
                var buddy = (AddonInventoryBuddy*)unit;
                PaintSlots(buddy->Slots, null, 70);
                foreach (var t in buddy->Tabs) SetTab(Owner(t.Value), false);
                break;
            case Kind.Retainer:
                ResetGrid("RetainerGrid");
                if (unit != null) for (var i = 0; i < 5; i++) SetTab(NodeAt(unit, 13 - i), false);
                break;
            case Kind.RetainerLarge:
                for (var p = 0; p < 5; p++) ResetGrid($"RetainerGrid{p}");
                if (unit != null) for (var i = 0; i < 3; i++) SetTab(NodeAt(unit, 67 - i), false);
                break;
            case Kind.Armoury:
                if (unit != null) PaintSlots(((AddonArmouryBoard*)unit)->Slots, null, 50);
                break;
        }
    }

    // ---- node helpers ----

    private AddonInventoryGrid* VisibleGrid(string name)
    {
        var grid = gameGui.GetAddonByName<AddonInventoryGrid>(name, 1);
        return grid != null && grid->AtkUnitBase.IsVisible ? grid : null;
    }

    private AddonInventoryGrid* FirstGrid(string name, string fallback)
    {
        var grid = VisibleGrid(name);
        return grid != null ? grid : VisibleGrid(fallback);
    }

    private void ResetGrid(string name)
    {
        var grid = gameGui.GetAddonByName<AddonInventoryGrid>(name, 1);
        if (grid != null)
            PaintSlots(grid->Slots, null, 35);
    }

    private static void PaintGrid(AddonInventoryGrid* grid, HitMap map, int page)
    {
        if (grid == null)
            return;
        var slots = grid->Slots;
        for (var cell = 0; cell < slots.Length; cell++)
            SetSlot(Owner(slots[cell].Value), map.IsHit(page, cell));
    }

    /// <summary>A window whose slots run on across its grids (saddlebag: 2 x 35, armoury: 1 x 50). Null map = all lit.</summary>
    private static void PaintSlots(Span<FFXIVClientStructs.Interop.Pointer<AtkComponentDragDrop>> slots, HitMap? map, int count)
    {
        for (var d = 0; d < Math.Min(slots.Length, count); d++)
            SetSlot(Owner(slots[d].Value), map is null || map.IsHit(d / map.PerGrid, d % map.PerGrid));
    }

    private static AtkResNode* Owner(AtkComponentBase* component) =>
        component == null ? null : (AtkResNode*)component->OwnerNode;

    private static AtkResNode* Owner(AtkComponentDragDrop* component) => Owner((AtkComponentBase*)component);

    private static AtkResNode* Owner(AtkComponentRadioButton* component) => Owner((AtkComponentBase*)component);

    private static void SetSlot(AtkResNode* node, bool lit)
    {
        if (node == null)
            return;
        var v = lit || !node->IsVisible() ? Lit : Dim;
        node->MultiplyRed = v;
        node->MultiplyGreen = v;
        node->MultiplyBlue = v;
    }

    private static void SetTab(AtkResNode* node, bool lit)
    {
        if (node == null)
            return;
        var v = lit ? TabLit : TabPlain;
        node->MultiplyRed = v;
        node->MultiplyGreen = v;
        node->MultiplyBlue = v;
    }

    private static AtkResNode* NodeAt(AtkUnitBase* unit, int index) =>
        unit == null || index < 0 || index >= unit->UldManager.NodeListCount ? null : unit->UldManager.NodeList[index];

    /// <summary>A small (armoury-style) tab is the selected one when its first child node shows.</summary>
    private static bool SmallTabSelected(AtkResNode* node)
    {
        if (node == null)
            return false;
        var component = node->GetComponent();
        if (component == null || component->UldManager.NodeListCount <= 1)
            return false;
        var child = component->UldManager.NodeList[1];
        return child != null && child->IsVisible();
    }

    /// <summary>The window frame's focus glow (node 3 of the window component) shows on the window that has focus.</summary>
    private static bool IsFocused(AtkUnitBase* unit)
    {
        var window = unit->WindowNode;
        if (window == null || window->Component == null || window->Component->UldManager.NodeListCount <= 3)
            return false;
        var glow = window->Component->UldManager.NodeList[3];
        return glow != null && glow->IsVisible();
    }
}
