using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core.Generated;
using ZKube.Integration.App;
using ZKube.Integration.Client;
using ZKube.Integration.Execution;
using UnityEngine;
using ZKube.Presentation;

namespace ZKube.Integration.Presentation
{
    public sealed partial class MoneyAppAdapter
    {
        private MoneyRead<MoneyKreditState> kreditRead;
        private bool browsingKredits, economyActionPending, economyReadbackNeeded;
        public bool BrowsingKredits => browsingKredits;
        public bool EconomyActionPending => economyActionPending;

        public Task OpenKredits() => Run(async (epoch, token) => {
            if (identity.Owner == null) return;
            CloseProductViews(); browsingKredits = true;
            await RefreshKreditPage(epoch, token);
        }, true);

        private void CloseKreditView() { ClearKreditObservation(); browsingKredits = false; shownKredits = null; kreditGainUntil = 0; actingPack = 0; }
        private void ClearKreditObservation() { kreditRead = null; pageNotice = null; Present(); }
        private async Task RefreshKreditPage(long epoch, CancellationToken token)
        {
            ClearKreditObservation();
            if (identity.Owner == null) { CloseKreditView(); return; }
            Notice(Words.ArenaKreditsChecking); Status = "Checking Kredits…";
            var result = await Flow.RefreshKredits(token);
            if (!Current(epoch) || !browsingKredits) return;
            kreditRead = result; economyReadbackNeeded = false; pageNotice = null; AwaitLaunch(result.Value.Launched);
            ulong balance = result.Value.Profile.Kredits;
            if (shownKredits.HasValue && balance > shownKredits.Value) { kreditsBefore = shownKredits.Value; kreditGainUntil = Time.unscaledTime + KreditGainSeconds; }
            shownKredits = balance;
            if (result.Value.PreviousOperation != null) ShowReceipt(result.Value.PreviousOperation, identity.Owner);
            Present(); Status = "Kredits updated";
        }
        private void RefreshKreditIdentity()
        {
            if (economyReadbackNeeded && browsingKredits && !Busy && !paused)
            { economyReadbackNeeded = false; _ = RefreshOverview(); return; }
            if (browsingKredits && kreditGainUntil > 0 && Time.unscaledTime >= kreditGainUntil) { kreditGainUntil = 0; Present(); }
            if (!browsingKredits || kreditRead == null || kreditRead.IsCurrent) return;
            ClearKreditObservation();
        }
        private bool CanBuyKredits() => browsingKredits && !Busy && !sessionActionPending && !economyActionPending &&
            !paused && !detached && isActiveAndEnabled && kreditRead != null && kreditRead.IsCurrent && kreditRead.Value.Pending == null && kreditRead.Value.Launched;

        public static string KreditPurchaseLabel(uint pack) => "Buy " + pack + (pack == 1 ? " Kredit" : " Kredits") + " · " + Price(pack);
        private static string Price(uint pack) => MoneyText.Sol(checked(pack * (ulong)Protocol.EntryLamports));
        private uint actingPack;
        private ulong? shownKredits;
        private ulong kreditsBefore;
        private float kreditGainUntil;
        public const float KreditGainSeconds = 2.5f;
        public Task PurchaseKredits(uint pack)
        {
            if (!CanBuyKredits() || !SessionViewPolicy.KreditPacks.Contains(pack)) return Task.CompletedTask;
            actingPack = pack;
            return Act("kredit purchase", false, async token => (await Flow.BuyKredits(pack, token)).Value, RefreshKreditPage, () => _ = PurchaseKredits(pack));
        }

        private PanelPageView KreditPage()
        {
            var back = Leading(null, () => _ = OpenDaily(), PageAvailable);
            var page = new PanelPageView { Key = "Kredits", Title = Words.ArenaKreditsTitle, Back = back, Tab = AppPage.Home };
            var terms = PanelBlock.Text("Kredit terms", Words.ArenaKreditsTerms, SkinTokens.TextMuted, true);
            PackView[] Cards(Func<uint, PackView> card) => SessionViewPolicy.KreditPacks.Select(card).ToArray();
            PackView Plain(uint pack) => new PackView { Name = "Pack " + pack, Art = pack == 1 ? SkinSlots.Pack1 : pack == 10 ? SkinSlots.Pack10 : SkinSlots.Pack25,
                Count = pack.ToString(CultureInfo.InvariantCulture), Price = Price(pack), Dim = true };
            if (kreditRead == null)
            {
                bool failed = failure != null && !Busy;
                var waiting = new List<PanelBlock> { PanelBlock.Space(), PanelBlock.Balance(null, null, null, failed ? Words.ArenaKreditsNotLoaded : pageNotice ?? Words.ArenaKreditsReading) };
                waiting.Add(PanelBlock.PackRow(Cards(Plain), failed ? failure : null));
                if (failed) page.Primary = PageAction(Words.ActionTryAgain, () => _ = RefreshOverview(), () => PageAvailable() && !Busy, "Try again", SkinSlots.IconRetry);
                waiting.Add(terms);
                page.Key = "Kredits waiting"; page.Blocks = waiting.ToArray();
                return page;
            }
            var state = kreditRead.Value; ulong balance = state.Profile.Kredits;
            string figure = balance.ToString(CultureInfo.InvariantCulture), entries = Words.ArenaKreditsEntries((long)balance);
            var blocks = new List<PanelBlock> { PanelBlock.Space() };
            if (!state.Launched)
            {
                blocks.Add(PanelBlock.Balance(figure, null, null, Words.ArenaOpensSoon));
                blocks.Add(PanelBlock.PackRow(Cards(Plain)));
                page.Primary = Leading(Words.ArenaPlayCampaign, () => _ = OpenCampaign(), () => PageAvailable(), "Play Campaign", SkinSlots.IconPlay);
                blocks.Add(terms); page.Blocks = blocks.ToArray();
                return page;
            }
            bool acting = economyActionPending || sessionActionPending, pending = state.Pending != null, waits = acting || pending;
            string refused = RefusalFor("Kredits");
            bool known = SessionViewPolicy.KreditPacks.Contains(actingPack), onBalance = waits && !known && refused == null;
            bool gained = Time.unscaledTime < kreditGainUntil && balance > kreditsBefore;
            blocks.Add(onBalance ? PanelBlock.Balance(null, null, null, Words.ArenaKreditsConfirming)
                : PanelBlock.Balance(figure, entries, Price(1), null, gained ? "+" + (balance - kreditsBefore).ToString(CultureInfo.InvariantCulture) : null,
                    gained ? kreditsBefore.ToString(CultureInfo.InvariantCulture) : null));
            var cards = Cards(pack => {
                var card = Plain(pack); bool own = known && pack == actingPack;
                if (refused != null && own)
                { card.Dim = false; card.Refused = true; card.Price = Words.ActionTryAgain; card.Buy = PageAction(Words.ActionTryAgain, refusalRetry, () => PageAvailable() && !Busy, "Try again"); }
                else if (waits && refused == null) { if (own) { card.Dim = false; card.Buy = Progressing(); card.Price = card.Buy.Label; } }
                else { card.Dim = false; uint selected = pack; card.Buy = PageAction(Price(pack), () => _ = PurchaseKredits(selected), CanBuyKredits, KreditPurchaseLabel(pack)); }
                return card;
            });
            int from = gained ? Array.IndexOf(SessionViewPolicy.KreditPacks.ToArray(), (uint)(balance - kreditsBefore)) : -1;
            blocks.Add(PanelBlock.PackRow(cards, refused ?? (slow && waits ? StillChecking : null), refused == null, from));
            if (refused != null && !known) page.Primary = PageAction(Words.ActionTryAgain, refusalRetry, () => PageAvailable() && !Busy, "Try again", SkinSlots.IconRetry);
            if (!waits && ownerRead != null && ownerRead.IsCurrent && ownerRead.Value.Session != null && ownerRead.Value.Session.Status == "none")
                page.Tertiary = Leading(Words.ArenaDeviceSetUp, () => _ = OpenSession(), () => PageAvailable() && !Busy, "Set up device", SkinSlots.IconDevice);
            if (acting && (actionStep == "wallet" || actionStep == null)) page.Destructive = Disconnecting();
            blocks.Add(terms);
            page.Blocks = blocks.ToArray();
            return page;
        }
    }
}
