using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// BATTLE ACTIONS - who does what to whom: "Gengen attacks Holly Boy 1 for 25 damage".
//
// Suikoden I decides as it goes. check_meichu rolls whether a blow lands (0 = miss),
// check_critical whether it is critical, kabau_check who jumps in the way, and
// every number on the screen passes through damage_disp (below zero = healing).
// Its fighters do not wait for each other: the next one is already swinging before the
// number of the last one shows. So each blow is remembered with the fighter it is meant for.
//
// Suikoden II works a round out beforehand into a chain of ACTION_DATA: who acts,
// what kind (AD_*), and a list of REACTION_DATA: on whom, how (RAD_*) and how much.
// battle_turn02 starts an action, ReactionDataSetChara shows one of its reactions.
//
// Attacks are one sentence, said when the number appears. Items, runes and unites are
// named when they start, and then each number is said as it appears.
// Fighters are counted from 0 here, party first, as in BattleNarrator.
// ─────────────────────────────────────────────────────────────────────────────
internal static class BattleActions
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>Every number of Suikoden I is heard here, so nobody else needs to watch for them.</summary>
    internal static bool Hears1 { get; private set; }

    internal static int Hook(Func<Type, string, string, string, int> patch)
    {
        int n = 0;
        var one = Gsd.FindIn("GSD1.dll", "BattleBase");
        if (one != null)
        {
            int numbers = patch(one, "damage_disp", nameof(Number1Post), null);
            Hears1 = numbers > 0;
            n += numbers;
            n += patch(one, "battle_turn02", null, nameof(Turn1Pre));
            n += patch(one, "battle_main_initialize", null, nameof(Round1Pre));
            n += patch(one, "check_meichu", nameof(Aim1Post), null);
            n += patch(one, "check_critical", nameof(Critical1Post), null);
            n += patch(one, "kabau_check", nameof(Cover1Post), null);
            n += patch(one, "player_item_sub", nameof(Item1Post), nameof(Item1Pre));
            n += patch(one, "kyoryoku_magic_check", nameof(Combined1Post), null);
            n += patch(one, "player_magic_sub", nameof(Magic1Post), null);
            n += patch(one, "player_kyoryoku_sub", nameof(Unite1Post), null);
        }
        var two = Gsd.FindIn("GSD2.dll", "BattleManager");
        if (two != null) n += patch(two, "battle_turn02", null, nameof(Turn2Pre));
        var fighter = Gsd.FindIn("GSD2.dll", "PM_DATA");
        if (fighter != null) n += patch(fighter, "ReactionDataSetChara", nameof(Reaction2Post), null);
        var player = Gsd.FindIn("GSD2.dll", "BattlePlayerCharacter");
        if (player != null)
        {
            n += patch(player, "ItemNormalFunc", nameof(Item2Post), null);
            n += patch(player, "OfudaFunc", nameof(Item2Post), null);
            n += patch(player, "DishNormalFunc", nameof(Dish2Post), null);
            n += patch(player, "DishMagicFunc", nameof(Dish2Post), null);
        }
        return n;
    }

    internal static void Clear()
    {
        Forget1(); _itemName = null; _combined = 0;
        _action = null; _items2.Clear();
    }

    // ── what is going on ────────────────────────────────────────────────────

    private enum Kind { None, Attack, Named }

    private static Kind _kind;
    private static int _actor = -1;

    /// <summary>Suikoden I: a blow that has been rolled but whose number is not on the screen yet.</summary>
    private sealed class Pending { public int By, On; public bool Critical; }

    private static readonly List<Pending> _blows = new();
    private static readonly Dictionary<int, int> _missed = new();    // who missed, and whom: they may be answered
    private static Pending _last;                                    // the one being rolled right now

    /// <summary>Suikoden I: the round has only begun, so a number now is nobody's doing.</summary>
    internal static bool NobodyActs => _kind == Kind.None && _actor < 0;

    private static string Name(int i) => BattleNarrator.NameOf(i);

    private static void Say(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return;
        Plugin.Logger.LogInfo("[Battle] action: " + s);
        Speech.Speak(s, false);
    }

    private static void Missed(int by, int whom)
    {
        if (Name(by) == null) return;
        Say(Name(whom) is { } other ? $"{Name(by)} attacks {other}, but misses" : $"{Name(by)} attacks, but misses");
    }

    /// <summary>"Gengen attacks Holly Boy for 25 damage", or null when nobody can be named.</summary>
    private static string Blow(int by, int whom, int amount, bool critical, string verb = "attacks")
    {
        if (by == whom || Name(by) is not { } a || Name(whom) is not { } b) return null;
        return amount <= 0 ? $"{a} {verb} {b}, no damage"
            : $"{a} {verb} {b} for {amount} damage{(critical ? ", critical hit" : "")}";
    }

    private static string Clean(string s) =>
        string.IsNullOrWhiteSpace(s) ? null : Dlg.Clean(DescriptionReader.StripTags(s)).Trim();

    private static int Int(object o, string member) => Convert.ToInt32(UiText.Member(o, member) ?? 0);

    private static object StaticOf(Type t, string name) => t?.GetProperty(name, Any)?.GetValue(null);

    private static readonly HashSet<string> _failed = new();

    private static void Guard(string where, Action what)
    {
        try { what(); }
        catch (Exception e)
        {
            if (_failed.Add(where)) Plugin.Logger.LogWarning($"[Battle] {where}: {e.GetBaseException().Message}");
        }
    }

    // ── Suikoden I ──────────────────────────────────────────────────────────

    private static string _itemName;
    private static int _combined;
    private static MethodInfo _text1;

    private static object Work1() => StaticOf(Gsd.FindIn("GSD1.dll", "BattleBase"), "battle_work");

    private static object Fighter1(int chara) => UiText.Element(UiText.Member(Work1(), "pm_data"), chara);

    private static object Person1(int chara)
    {
        var data = UiText.Element(UiText.Member(Work1(), "p_battle_data"), chara);
        return UiText.Member(UiText.Member(data, "player_data"), "player_base");
    }

    private static string Text1(object holder)
    {
        int id = Int(holder, "name");
        if (id == 0) return null;
        _text1 ??= Gsd.FindIn("GSD1.dll", "G1_string_id_h")?.GetMethod("G1_SID_MSG", new[] { typeof(int) });
        return Clean(_text1?.Invoke(null, new object[] { id }) as string);
    }

    private static void Forget1() { _kind = Kind.None; _actor = -1; _last = null; _blows.Clear(); _missed.Clear(); }

    // The new round may begin with somebody recovering: nobody's doing.
    private static void Round1Pre() => Forget1();

    // battle_turn02 runs again and again while it waits, so only a new fighter counts.
    private static void Turn1Pre() => Guard("turn 1", () =>
    {
        int now = Int(Work1(), "battle_chara_no") - 1;
        if (now == _actor) return;
        _actor = now; _last = null; _kind = Kind.Attack;
    });

    private static void Aim1Post(int __0, int __1, int __result) => Guard("aim", () =>
    {
        int by = __0 - 1, on = __1 - 1;
        _kind = Kind.None; _last = null; _missed.Remove(by);         // from here on the blow itself knows who struck
        if (__result == 0) { _missed[by] = on; Missed(by, on); }
        else _blows.Add(_last = new Pending { By = by, On = on });
    });

    // Rolled in the same breath as the blow.
    private static void Critical1Post(int __result) { if (_last != null) _last.Critical = __result != 0; }

    private static void Cover1Post(int __1, int __result) => Guard("cover", () =>
    {
        if (__result <= 0 || __result == __1) return;
        if (_last != null) _last.On = __result - 1;
        if (Name(__result - 1) is { } a && Name(__1 - 1) is { } b) Say($"{a} covers {b}");
    });

    // The last one of an item is gone once the turn has begun.
    private static void Item1Pre(int __0) => Guard("item", () =>
    {
        _itemName = null;
        int slot = Int(Fighter1(__0), "c_item");
        var item = UiText.Element(UiText.Member(Person1(__0), "item"), slot);
        if (item == null) return;
        var table = StaticOf(Gsd.FindIn("GSD1.dll", "G_item_c_data"), "item_data_table");
        _itemName = Text1(UiText.Element(table, Int(item, "item_id")));
    });

    // These answer above zero once, when it really begins. Zero is waiting, below is given up.
    private static void Item1Post(int __0, int __result)
    {
        if (__result > 0) Begin1(__0, "uses " + (_itemName ?? "an item"));
    }

    private static void Combined1Post(int __result) => _combined = __result;

    private static void Magic1Post(int __0, int __result) => Guard("magic", () =>
    {
        if (__result <= 0) { _combined = 0; return; }
        var runes = Gsd.FindIn("GSD1.dll", "G_monsyo_c_data");
        int rune = Int(UiText.Member(Person1(__0), "monsyo_data"), "monsyo_id");
        var data = UiText.Element(StaticOf(runes, "monsyo_data_table"), rune);
        int spell = _combined > 0 ? _combined : Convert.ToInt32(UiText.Element(UiText.Member(data, "magic"), Int(Fighter1(__0), "c_item")) ?? 0);
        _combined = 0;
        bool special = (Int(data, "type") & 0xff) == 1;             // an attack of its own instead of spells
        var table = special ? StaticOf(runes, "tokusyu_kogeki_table") : StaticOf(Gsd.FindIn("GSD1.dll", "BattleBase"), "magic_data_table");
        string runeName = Text1(data), name = Text1(UiText.Element(table, spell));
        Begin1(__0, special ? "uses " + (name ?? runeName ?? "a rune") : "casts " + (name ?? runeName ?? "a spell"));
    });

    private static void Unite1Post(int __0, int __result) => Guard("unite", () =>
    {
        if (__result <= 0) return;
        int which = Int(Fighter1(__0), "c_item");
        var table = StaticOf(Gsd.FindIn("GSD1.dll", "BattleBase"), "kyoryoku_data_table");
        var together = new List<string>();
        for (int i = 1; i <= Int(Work1(), "player_kazu"); i++)
        {
            var one = Fighter1(i);
            if (Int(one, "c_koudou") == 4 && Int(one, "c_item") == which && Name(i - 1) is { } n) together.Add(n);
        }
        string name = Text1(UiText.Element(table, which)) ?? "a unite attack";
        Begin1(__0, "uses " + name, together.Count > 1 ? $"{And(together)} use {name}" : null);
    });

    private static void Begin1(int chara, string what, string together = null) => Guard("begin", () =>
    {
        _kind = Kind.Named; _actor = chara - 1; _last = null;
        Say(together ?? (Name(_actor) is { } who ? $"{who} {what}" : null));
    });

    private static string And(List<string> names) => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    // damage_disp(chara_no, damage_point, isHeal): the number that flies off a fighter.
    private static void Number1Post(int __0, int __1) => Guard("number", () =>
    {
        int i = __0 - 1, amount = Math.Abs(__1);
        bool healed = __1 < 0;
        if (!healed && (Int(Fighter1(__0), "status") & 0x8000) != 0) amount = 0;      // nothing can hurt them now
        string say = null;
        if (!healed)
        {
            int k = _blows.FindIndex(x => x.On == i);
            if (k >= 0) { var blow = _blows[k]; _blows.RemoveAt(k); say = Blow(blow.By, i, amount, blow.Critical); }
            else if (_missed.Remove(i, out int other)) say = Blow(other, i, amount, false, "counterattacks");
            else if (_kind == Kind.Attack) say = Blow(_actor, i, amount, false);      // an enemy's own trick, which is not rolled
        }
        BattleNarrator.Number(i, amount, healed, say);
    });

    // ── Suikoden II ─────────────────────────────────────────────────────────

    // AD_*
    private const int Attack = 0, Chain = 1, Miss = 2, Counter = 3, Magic = 4, UseItem = 5, Unite = 7, Special = 10, Covered = 12, ReMagic = 14;
    // RAD_*
    private const int Hit = 0, CriticalHit = 1, MissedIt = 2, Answers = 3, Covers = 4, Recovers = 6, Resisted = 8, Nothing = 99;

    private static object _action;                                   // kept, so its address is not given to another
    private static readonly Dictionary<int, string> _items2 = new();
    private static MethodInfo _text2, _magic2, _data2;

    private static string Text2(object holder)
    {
        int id = Int(holder, "name");
        if (id == 0) return null;
        _text2 ??= Gsd.FindIn("GSD2.dll", "string_h")?.GetMethod("SID_MAIN", new[] { typeof(int) });
        return Clean(_text2?.Invoke(null, new object[] { id }) as string);
    }

    private static string Spell2(int no)
    {
        _magic2 ??= Gsd.FindIn("GSD2.dll", "G2_SYS")?.GetMethod("G2_magi_data", Any);
        return Text2(_magic2?.Invoke(null, new object[] { no }));
    }

    // Worked out before the round is shown, so it is kept until that fighter's turn.
    private static void Item2Post(object __instance, byte __0) => Guard("item 2", () => _items2[Int(__instance, "chara_no")] = Item2(0, __0));
    private static void Dish2Post(object __instance, byte __0) => Guard("dish 2", () => _items2[Int(__instance, "chara_no")] = Item2(6, __0));

    private static string Item2(int kind, int no)
    {
        _data2 ??= Gsd.FindIn("GSD2.dll", "G2_SYS")?.GetMethod("G2_data_get", Any);
        return Clean(UiText.Member(_data2?.Invoke(null, new object[] { null, kind, no }), "NameText") as string);
    }

    private static List<object> Reactions(object action)
    {
        var list = UiText.Member(action, "reaction_data");
        var res = new List<object>();
        int count = Math.Min(40, Convert.ToInt32(UiText.Member(list, "Count") ?? 0));
        for (int i = 0; i < count; i++) if (UiText.Element(list, i) is { } r) res.Add(r);
        return res;
    }

    private static bool Same(object a, object b) =>
        a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase x && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase y && x.Pointer == y.Pointer;

    private static void Turn2Pre(object __instance) => Guard("turn 2", () =>
    {
        var work = UiText.Member(__instance, "battle_work");
        int by = Int(work, "battle_chara_no");
        var action = UiText.Member(UiText.Element(UiText.Member(work, "pm_data"), by), "action_data");
        if (action == null || Same(action, _action)) return;
        _action = action;

        int type = Int(action, "action_type"), first = Convert.ToInt32(UiText.Element(UiText.Member(action, "data"), 0) ?? 0);
        var reactions = Reactions(action);
        Plugin.Logger.LogInfo($"[Battle] fighter {by}: action {type}, data {first}, " +
            string.Join(" ", reactions.Select(r => $"[{Int(r, "mokuhyo")}: {Int(r, "reaction_type")}, {Int(r, "damage")}]")));
        if (Name(by) is not { } who) return;

        // One target is worth naming; for more, the numbers tell.
        var whom = reactions.Where(r => Int(r, "reaction_type") != Nothing).Select(r => Int(r, "mokuhyo")).Distinct().ToList();
        string on = whom.Count == 1 && whom[0] != by && Name(whom[0]) is { } other ? " on " + other : "";
        switch (type)
        {
            case Miss:
                Missed(by, reactions.Count > 0 ? Int(reactions[0], "mokuhyo") : -1);
                break;
            case Magic:
                Say(_items2.Remove(by, out var scroll) && scroll != null
                    ? $"{who} uses {scroll}{on}" : $"{who} casts {Spell2(first) ?? "a spell"}{on}");
                break;
            case UseItem:
                _items2.Remove(by, out var item);
                Say($"{who} uses {item ?? "an item"}{on}");
                break;
            case Unite:
                Say(Unite2(work, by, who) + on);
                break;
            case Special:
                Say($"{who} uses a special attack{on}");
                break;
            case ReMagic:
                Say("The spell is reflected");
                break;
        }
    });

    private static string Unite2(object work, int by, string who)
    {
        var all = UiText.Member(work, "pm_data");
        int which = Int(UiText.Element(all, by), "c_item");
        string name = Text2(UiText.Element(UiText.Member(work, "unite_data_table"), which)) ?? "a unite attack";
        var together = new List<string>();
        for (int i = 0; i < Int(work, "player_kazu"); i++)
        {
            var one = UiText.Element(all, i);
            if (Int(one, "c_koudou") == 4 && Int(one, "c_item") == which && Name(i) is { } n) together.Add(n);
        }
        return together.Count > 1 ? $"{And(together)} use {name}" : $"{who} uses {name}";
    }

    // PM_DATA.ReactionDataSetChara(int data_no), called on the one who acts.
    private static void Reaction2Post(object __instance, int __0) => Guard("reaction", () =>
    {
        int by = Int(__instance, "chara_no");
        var action = UiText.Member(__instance, "action_data");
        var reaction = UiText.Element(UiText.Member(action, "reaction_data"), __0);
        if (reaction == null) return;
        int type = Int(action, "action_type"), how = Int(reaction, "reaction_type"), whom = Int(reaction, "mokuhyo"), amount = Int(reaction, "damage");
        bool blow = type is Attack or Chain or Miss or Counter or Covered;
        switch (how)
        {
            case Hit or CriticalHit:
                string say = null;
                if (blow)
                {
                    // The one who acts is struck: the first they went for has answered.
                    int answer = whom != by ? -1 : Reactions(action).Select(r => Int(r, "mokuhyo")).FirstOrDefault(m => m != by, -1);
                    say = whom == by ? Blow(answer, by, amount, how == CriticalHit, "counterattacks")
                        : Blow(by, whom, amount, how == CriticalHit, type == Counter ? "counterattacks" : "attacks");
                }
                BattleNarrator.Shown(whom);
                BattleNarrator.Number(whom, amount, false, say);
                break;
            case Recovers:
                BattleNarrator.Shown(whom);
                BattleNarrator.Number(whom, amount, true, null);
                break;
            case MissedIt when type != Miss:
                if (blow) Missed(by, whom);
                else if (Name(whom) is { } n) Say("Misses " + n);
                break;
            case Resisted when !blow:
                if (Name(whom) is { } spared) Say("No effect on " + spared);
                break;
            case Covers:
                if (Name(whom) is { } hero) Say(hero + " steps in to cover");
                break;
        }
    });
}
