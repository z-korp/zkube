using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core.Generated;

namespace ZKube.Presentation
{
    public enum AppPage { Home, Campaign, Level, Profile, Settings, Result }

    public sealed class PageAction
    {
        public string Label;
        public string Short;
        public string Name;
        public string Progress;
        public string Icon;
        public bool Enabled = true;
        public bool Opens;
        public Func<bool> CanInvoke;
        public Action Invoke;
        public bool Available => Enabled && (CanInvoke?.Invoke() ?? true);
    }

    public sealed class CampaignTrialView
    {
        public byte Level, Stars;
        public bool Available, Playing;
        public Action Open;
        public Func<bool> CanOpen;
    }

    public sealed class CampaignPageView
    {
        public byte Realm;
        public int Stars;
        public string Locked, StoreProblem;
        public CampaignTrialView[] Trials = Array.Empty<CampaignTrialView>();
        public PageAction Previous, Next, Purchase, Restore;
    }

    public sealed class CampaignGoals
    {
        public uint Points;
        public byte PrimaryKind, PrimaryValue, PrimaryCount, SecondaryKind, SecondaryValue, SecondaryCount;
    }

    public sealed class CampaignOutcome
    {
        public byte Realm, Level, StarSources, EndReason, PreviousStars;
        public ulong Score;
        public uint MovesLeft, PrimaryProgress;
        public CampaignGoals Goals;
        public int Stars => (StarSources & 1) + (StarSources >> 1 & 1) + (StarSources >> 2 & 1);
    }

    public sealed class LevelPageView
    {
        public byte Realm, Level, Stars;
        public uint Moves;
        public CampaignGoals Goals;
        public PageAction Play, Map;
    }

    public sealed class CampaignSummaryView
    {
        public byte Realm;
        public int Stars, Levels;
        public CampaignTrialView[] Trials = Array.Empty<CampaignTrialView>();
        public PageAction Map;
    }

    public sealed class DailyPageView
    {
        public uint Day;
        public byte Realm, ObjectiveKind, ObjectiveValue;
        public long ClosesAt;
        public long NextOpensAt;
        public ulong Score, ObjectiveTotal;
        public Func<long> Now;
        public string Status;
        public string[] Facts = Array.Empty<string>();
        public PageAction[] Actions = Array.Empty<PageAction>();
        public ArcadeView Arcade;
        public bool NoTabs;
    }

    public sealed class ArcadeView
    {
        public string Pot;
        public string Headline;
        public string Reason, Detail;
        public bool Warning;
        public string Deposit, EntryNeeds;
        public string Kredits;
        public KreditLevel KreditLevel;
        public PageAction OpenKredits;
        public bool HasBoards;
        public BoardColumnView[] Boards;
        public string BoardsNotice;
        public PageAction BoardsRetry;
        public PageAction Claims;
    }
    public enum KreditLevel { Enough, Last, None }

    public sealed class BoardRowView
    {
        public string Rank, Player, Value, Payout, Note;
        public bool Yours, Unofficial;
    }
    public sealed class BoardColumnView
    {
        public string Name, Pictogram, Chip, Empty;
        public BoardRowView[] Rows = Array.Empty<BoardRowView>();
        public BoardRowView Yours;
        public PageAction Open;
        public BoardRowView Pinned(int shown) => Rows.Take(shown).Any(row => row.Yours) ? null : Yours;
    }

    public sealed class ProfileChoiceView
    {
        public byte Id, Realm;
        public string Name, Detail;
        public bool Available;
        public Action Select;
        public Func<bool> CanSelect;
    }

    public sealed class ProfilePageView
    {
        public string Name, Badge, Worn, Notice;
        public UnityEngine.Texture2D Avatar;
        public byte Realm, Emblem;
        public byte? Tier;
        public ulong? LadderPoints;
        public byte LadderTier;
        public PageAction Records, ChooseBorder;
        public int Stars;
        public ulong Streak, BestDailyScore;
        public ProfileChoiceView[] Emblems = Array.Empty<ProfileChoiceView>();
        public PageAction Tertiary;
    }

    public sealed class SettingsPageView
    {
        public double Music, Effects;
        public bool Muted, ReducedMotion, Haptics, LargeText;
        public Action<double> SetMusic, SetEffects;
        public Action Unmute, ToggleMotion, ToggleHaptics, ToggleText;
        public PanelBlock[] Identity = Array.Empty<PanelBlock>();
        public PageAction Tertiary, Destructive;
    }

    public sealed class ResultPageView
    {
        public string ProductName, PlayerName, Mode, Notice;
        public uint Day;
        public byte Realm, ObjectiveKind, ObjectiveValue, StarSources;
        public ulong Score, ObjectiveTotal;
        public ulong? Streak;
        public bool HasResult, ShowStars, NativeSharing;
        public byte Level, EndReason;
        public uint MovesLeft, PrimaryProgress;
        public CampaignGoals Goals;
        public bool NewBest;
        public bool? NextOpen;
        public byte? Tier;
        public long NextOpensAt;
        public Func<long> Now;
        public bool Arcade;
        public Func<string, CancellationToken, Task<bool>> Share;
        public PageAction Done, Retry, Leaderboard;
        public TalkMoment? Speaks;
        public int SpeaksStars;
        public void DailyOutcome(bool beatsBest)
        {
            NewBest = beatsBest && Score > 0;
            Speaks = NewBest ? TalkMoment.NewBest : TalkMoment.Win; SpeaksStars = Score > 0 ? 2 : 1;
        }
    }

    public sealed class StepperView
    {
        public string Label, State, StateToken, Mark;
        public PageAction Previous, Next;
    }

    public sealed class PanelPageView
    {
        public string Key;
        public AppPage? Tab;
        public string Title, Subtitle;
        public PageAction Back;
        public PanelBlock[] Blocks = Array.Empty<PanelBlock>();
        public PageAction Primary, Secondary, Tertiary, Destructive;
        public StepperView Stepper;
        public PanelBlock Reason;
    }

    public enum PanelKind { Title, Text, Eyebrow, Figure, Split, Row, Icon, Portrait, Button, Pair, Bar, Card, Rows, Balance, Packs, Space }

    public sealed class PackView
    {
        public string Name, Art, Count, Price;
        public PageAction Buy;
        public bool Dim, Refused;
    }

    public sealed class PanelBlock
    {
        public PanelKind Kind;
        public string Name, Copy, Value, Caption, Token, Tag, TagToken, Sprite, Badge, Pictogram, Chip, Ring;
        public byte Emblem;
        public bool? Centered;
        public bool Dim, ChipAtEnd;
        public int Primary = -1;
        public PageAction Action;
        public PageAction[] Actions = Array.Empty<PageAction>();
        public PanelBlock[] Lines = Array.Empty<PanelBlock>();
        public BoardRowView[] Rows = Array.Empty<BoardRowView>();
        public PackView[] Packs = Array.Empty<PackView>();

        public static PanelBlock Title(string text, string token = SkinTokens.Text, bool? centered = null, string tag = null,
            string tagToken = SkinTokens.Positive, string name = null) =>
            new PanelBlock { Kind = PanelKind.Title, Name = name ?? text, Copy = text, Token = token, Centered = centered, Tag = tag, TagToken = tagToken };
        public static PanelBlock Text(string name, string text, string token = SkinTokens.Text, bool? centered = null) =>
            new PanelBlock { Kind = PanelKind.Text, Name = name, Copy = text, Token = token, Centered = centered };
        public static PanelBlock Eyebrow(string text, string token = SkinTokens.Accent, string tag = null, string tagToken = SkinTokens.Positive) =>
            new PanelBlock { Kind = PanelKind.Eyebrow, Name = text, Copy = text, Token = token, Tag = tag, TagToken = tagToken };
        public static PanelBlock Figure(string name, string caption, string value, string unit = null, string sprite = null, string token = SkinTokens.Accent) =>
            new PanelBlock { Kind = PanelKind.Figure, Name = name, Caption = caption, Value = value, Copy = unit, Sprite = sprite, Token = token };
        public static PanelBlock Split(string name, string caption, string value, string side, string badge = null) =>
            new PanelBlock { Kind = PanelKind.Split, Name = name, Caption = caption, Value = value, Copy = side, Badge = badge };
        public static PanelBlock Row(string name, string label, string value, string token = SkinTokens.Score, PageAction action = null,
            string sprite = null, string badge = null, bool dim = false, string detail = null, string icon = null, string tagToken = null, bool primary = false,
            string chip = null) =>
            new PanelBlock { Kind = PanelKind.Row, Name = name, Copy = label, Value = value, Token = token, Action = action, Sprite = sprite,
                Badge = badge, Dim = dim, Caption = detail, Pictogram = icon, Chip = chip, Tag = tagToken == null ? null : value, TagToken = tagToken, Primary = primary ? 0 : -1 };
        public static PanelBlock Icon(string slot, string token) =>
            new PanelBlock { Kind = PanelKind.Icon, Name = slot, Sprite = slot, Token = token };
        public static PanelBlock Portrait(byte emblem, string ring = SkinSlots.GuardianFrame) =>
            new PanelBlock { Kind = PanelKind.Portrait, Name = "Portrait", Emblem = emblem, Ring = ring };
        public static PanelBlock Button(PageAction action, bool primary, string icon = null) =>
            new PanelBlock { Kind = PanelKind.Button, Action = action, Primary = primary ? 0 : -1, Sprite = icon };
        public static PanelBlock Pair(PageAction left, PageAction right, int primary = -1) =>
            new PanelBlock { Kind = PanelKind.Pair, Actions = new[] { left, right }, Primary = primary };
        public static PanelBlock Bar(string name, string icon, string number, string words, bool chipAtEnd, params PageAction[] actions) =>
            new PanelBlock { Kind = PanelKind.Bar, Name = name, Sprite = icon, Value = number, Copy = words, ChipAtEnd = chipAtEnd, Actions = actions };
        public static PanelBlock Card(string name, params PanelBlock[] lines) =>
            new PanelBlock { Kind = PanelKind.Card, Name = name, Lines = lines };
        public static PanelBlock Balance(string figure, string entries, string price, string line = null, string gained = null, string from = null) =>
            new PanelBlock { Kind = PanelKind.Balance, Name = "Kredit balance", Value = figure, Copy = entries, Tag = price, Caption = line, Badge = gained, Chip = from };
        public static PanelBlock Space() => new PanelBlock { Kind = PanelKind.Space, Name = "Space" };
        public static PanelBlock PackRow(PackView[] packs, string reason = null, bool calm = false, int from = -1) =>
            new PanelBlock { Kind = PanelKind.Packs, Name = "Packs", Packs = packs, Caption = reason, Dim = calm, Primary = from };
        public static PanelBlock List(string name, BoardRowView[] rows, string divider = null, PageAction more = null, string empty = null) =>
            new PanelBlock { Kind = PanelKind.Rows, Name = name, Rows = rows, Caption = divider, Action = more, Copy = empty };
    }

    public interface IAppPageSource
    {
        CampaignPageView CampaignView();
        CampaignSummaryView CampaignSummary();
        LevelPageView LevelPage();
        DailyPageView DailyPage();
        ProfilePageView ProfilePage();
        SettingsPageView SettingsPage();
        ResultPageView ResultPage();
        bool CanNavigate(AppPage page);
        void Navigate(AppPage page);
        void Report(Exception error);
    }
}
