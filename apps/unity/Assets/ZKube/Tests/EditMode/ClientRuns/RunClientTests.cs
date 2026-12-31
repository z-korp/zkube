using ZKube.Integration.Tests;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using ZKube.Core;
using ZKube.Core.Generated;
using ZKube.Integration.Execution;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;
using ZKube.Presentation;

namespace ZKube.Integration.Client.Runs.Tests
{
    public sealed partial class RunClientTests
    {
        private static JObject Fixture(string name)
        {
            return ZKube.Integration.Tests.ProgramScenarios.Load(name);
        }
        private static AccountEnvelope Envelope(JToken row) => new AccountEnvelope((string)row["address"], (string)row["owner"], (bool)row["executable"], Convert.FromBase64String((string)row["data"]));

        [Test]
        public async Task StaleBoardCannotDelegateOrRequestVrfForASuccessorOrAnotherOwner()
        {
            foreach (bool delegated in new[] { false, true })
            {
                var env = await Environment.Create(); env.Http.States["daily"] = "prepared";
                var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                env.Http.ReplaceWithSuccessor(true, delegated);
                await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await provider.ResolveVrf(initial.Token, default));
                Assert.That(env.Http.Sent, Is.Empty); Assert.That(env.Native.KeyLoads, Is.Zero);
            }
            var switched = await Environment.Create(); switched.Http.States["daily"] = "prepared";
            var before = await switched.Client.Inspect();
            var stale = Provider(switched, before);
            await switched.Identity.Disconnect();
            using var other = new DeviceSigner(Enumerable.Repeat((byte)3, 32).ToArray());
            switched.Native.Owner = other.Address; await switched.Identity.Connect(other.Address);
            int requests = switched.Http.Requests;
            var error = await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await stale.ResolveVrf(before.Token, default));
            StringAssert.Contains("bound run identity changed", error.Message);
            Assert.That(switched.Http.Requests, Is.EqualTo(requests), "Reject stale owner before looking up or mutating another player's slot");
            Assert.That(switched.Http.Sent, Is.Empty); Assert.That(switched.Native.KeyLoads, Is.Zero);
        }

        [Test]
        public async Task BaseConsumptionWorksWithoutAnAvailableDeviceWhileErCommitStillRequiresOne()
        {
            foreach (string mode in new[] { "daily" })
            foreach (string unavailable in new[] { "missing", "expired", "revoked", "depleted" })
            {
                var env = await Environment.Create(); env.Http.States[mode] = "finished"; env.Http.Delegated.Remove(mode);
                env.Native.Seed = (unavailable != "missing") ? Enumerable.Repeat((byte)2, 32).ToArray() : null; env.Http.RevokedSession = unavailable == "revoked";
                env.Native.AllowCreation = () => true;
                if (unavailable == "expired") env.Now = env.SessionValidUntil;
                env.Http.SignerBalance = unavailable == "depleted" ? 0UL : 1000000000UL;
                var consumed = await env.Client.FinishAndSettle(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
                Assert.That(consumed.Phase, Is.EqualTo("consumed")); Assert.That(consumed.Token, Is.Null);
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "consume_arena_run" }));
                Assert.That(env.Http.SentFeePayers, Is.EqualTo(new[] { env.Owner }));
                ZKube.Integration.Tests.ProgramScenarios.Equivalent(Convert.FromBase64String(env.Http.SentTransactions.Single()), Convert.FromBase64String((string)env.Http.Runs["ownerConsume"][mode]));
                Assert.That(env.Native.KeyLoads, Is.EqualTo(2), "The session is checked for normal device settlement, then the install key signs the owner's recovery");
                Assert.That(env.Native.Creations, Is.EqualTo(unavailable == "missing" ? 1 : 0));
                Assert.That(TransactionSignatures.Describe(Convert.FromBase64String(env.Http.SentTransactions.Single())).Accounts.Count(account => account.Signer), Is.EqualTo(2));
                Assert.That(await env.Markers.Load(env.Owner), Is.Null);
                var er = await Environment.Create(); er.Http.States[mode] = "finished";
                er.Native.Seed = (unavailable != "missing") ? Enumerable.Repeat((byte)2, 32).ToArray() : null; er.Http.RevokedSession = unavailable == "revoked";
                if (unavailable == "expired") er.Now = er.SessionValidUntil;
                er.Http.SignerBalance = unavailable == "depleted" ? 0UL : 1000000000UL;
                await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await er.Client.FinishAndSettle(new RunPresentationBinding(await er.Client.Inspect(), new ActiveRunReconciler(er.Accounts))));
                Assert.That(er.Http.Sent, Is.Empty); Assert.That(await er.Markers.Load(er.Owner), Is.Not.Null);
            }
        }

        [Test]
        public async Task ConsumingAnOldRunNeverReturnsTheImmediatelyCreatedSuccessorToken()
        {
            var env = await Environment.Create(); env.Http.States["daily"] = "finished"; env.Http.Delegated.Remove("daily");
            env.Http.SuccessorAfterConsume = true;
            var consumed = await env.Client.FinishAndSettle(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
            Assert.That(consumed.Phase, Is.EqualTo("consumed")); Assert.That(consumed.Token, Is.Null);
            Assert.That((await env.Markers.Load(env.Owner)).ActiveRun, Is.EqualTo((string)env.Http.Runs["successor"]["address"]));
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "consume_arena_run" }));
        }

        [Test]
        public async Task PendingVrfResolvesAfterKeyLossWithoutAReplacementSessionOrRequest()
        {
            var env = await Environment.Create(); env.Http.States["daily"] = "awaitingVrf";
            env.Http.AdvancePendingVrf = true; env.Native.Seed = (false) ? Enumerable.Repeat((byte)2, 32).ToArray() : null;
            var result = await env.Client.ResolveVrf(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
            Assert.That(NativeEngine.Summary(result.Token).Phase, Is.EqualTo((byte)CorePhase.Playing));
            Assert.That(env.Native.KeyLoads, Is.Zero); Assert.That(env.Http.Sent, Is.Empty);
        }

        [Test]
        public async Task AnotherDeviceConsumingAndStartingANewRunCannotFulfillTheOldAction()
        {
            var env = await Environment.Create(); var initial = await env.Client.Inspect();
            var binding = new RunPresentationBinding(initial, new ActiveRunReconciler(env.Accounts));
            env.Http.ConsumeAfterAction = true;
            var result = await env.Client.Apply(binding.Accept(initial), binding, RunClientAction.Reroll);
            Assert.That(result.Phase, Is.EqualTo("consumed")); Assert.That(result.Token, Is.Null);
            Assert.That((await env.Markers.Load(env.Owner)).ActiveRun, Is.EqualTo((string)env.Http.Runs["successor"]["address"]));
            Assert.That(await env.Journal.Load(env.Owner), Is.Null);
        }

        [Test]
        public async Task EveryRollupPlanAsksTheRollupOnlyWhatItAnswers()
        {
            Assert.That(SolanaRpcTransport.RollupMethods, Is.SubsetOf(TestHttp.RollupAnswers));
            Assert.That(TestHttp.RollupAnswers, Has.None.EqualTo("getMinimumBalanceForRentExemption"));
            void OnlyWhatItAnswers(Environment env, params string[] sent)
            {
                Assert.That(env.Http.Sent, Is.EqualTo(sent));
                var asked = env.Http.Transport.AskedOfTheRollup;
                Assert.That(asked, Does.Contain("sendTransaction"), string.Join(",", sent));
                Assert.That(asked, Is.SubsetOf(SolanaRpcTransport.RollupMethods), string.Join(",", sent));
            }
            var opening = await Environment.Create(); opening.Http.Prepare("daily"); opening.Http.FailClaims = true;
            await opening.Client.StartDaily();
            var ready = await opening.Client.ResolveVrf(new RunPresentationBinding(await opening.Client.Inspect(), new ActiveRunReconciler(opening.Accounts)));
            Assert.That(NativeEngine.Summary(ready.Token).Phase, Is.EqualTo((byte)CorePhase.Playing));
            OnlyWhatItAnswers(opening, "enter_arena", "delegate_active_run", "request_vrf");

            var playing = await Environment.Create(); var initial = await playing.Client.Inspect();
            var provider = Provider(playing, initial);
            var acted = await provider.Submit(provider.Bind(initial).Accepted, new BoardAction(BoardActionKind.Reroll), default);
            Assert.That(NativeEngine.Summary(acted).ActionCounter, Is.EqualTo(1));
            OnlyWhatItAnswers(playing, "request_reroll");

            var ending = await Environment.Create(); await ending.Client.Inspect();
            var settled = await ending.Client.FinishAndSettle(new RunPresentationBinding(await ending.Client.Inspect(), new ActiveRunReconciler(ending.Accounts)));
            Assert.That(settled.Marker, Is.Null);
            OnlyWhatItAnswers(ending, "finish_run", "commit_run", "consume_arena_run");
        }

        [Test]
        public async Task ArcadePreparesDelegatesAndRequestsOpeningVrfWithUnavailableOptionalClaims()
        {
            foreach (string mode in new[] { "daily" })
            {
                var env = await Environment.Create(); env.Http.Prepare(mode); env.Http.FailClaims = true;
                var prepared = await env.Client.StartDaily();
                Assert.That(prepared.Phase, Is.EqualTo("delegated"));
                Assert.That(NativeEngine.Summary(prepared.Token).Phase, Is.EqualTo((byte)CorePhase.AwaitingVrf));
                var ready = await env.Client.ResolveVrf(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
                Assert.That(NativeEngine.Summary(ready.Token).Phase, Is.EqualTo((byte)CorePhase.Playing));
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "enter_arena", "delegate_active_run", "request_vrf" }));
                Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
            }
        }

        [Test]
        public async Task EntryComposesAtMostTwoProvenClaimsAndNoOpClaimsNeverRetry()
        {
            var env = await Environment.Create(); env.Http.Prepare("daily"); env.Http.IncludeClaims = true;
            var result = await env.Client.StartDaily();
            Assert.That(result.Phase, Is.EqualTo("delegated"));
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "claim_daily_prize", "claim_daily_prize", "enter_arena", "delegate_active_run" }));
            Assert.That(env.Http.SentTransactions, Has.Count.EqualTo(1));
            int packet = Convert.FromBase64String(env.Http.SentTransactions.Single()).Length;
            TestContext.WriteLine("Composed entry packet: " + packet + " bytes");
            Assert.That(packet, Is.LessThanOrEqualTo(SolanaWire.PacketBytes));
            string idl = ZKube.Integration.Tests.TestBootstrap.ProtocolJson;
            var protocol = new ProtocolBindings(idl);
            var claims = TransactionSignatures.Describe(Convert.FromBase64String(env.Http.SentTransactions.Single())).Instructions
                .Where(i => i.ProgramId == protocol.ProgramId).Select(protocol.DecodeInstruction).Take(2).ToArray();
            var boards = Fixture("plans")["boards"];
            Assert.That(claims.Select(c => c.Accounts["arena_board"]), Is.EqualTo(boards.Take(2).Select(b => (string)b["envelope"]["address"])));
            Assert.That(await env.Journal.Load(env.Owner), Is.Null);
        }

        [Test]
        public async Task AnEntryCarriesOnlyTheFinalizationsItsSimulationAccepts()
        {
            var backlog = Fixture("economy")["cadence"]["backlog"];
            foreach (var (fitting, sent) in new[] {
                (2, new[] { "prepare_arena_daily", "finalize_arena_daily", "finalize_arena_daily", "enter_arena", "delegate_active_run" }),
                (1, new[] { "prepare_arena_daily", "finalize_arena_daily", "enter_arena", "delegate_active_run" }),
                (0, new[] { "prepare_arena_daily", "enter_arena", "delegate_active_run" }) })
            {
                var env = await Environment.Create(); env.Http.Prepare("daily"); env.Http.IncludeClaims = true;
                env.Http.Extra.Add(backlog["start"]); env.Http.Extra.AddRange(backlog["dailies"]);
                env.Http.Extra.Add(TestClock.Sysvar((long)Fixture("plans")["inputs"]["now"]));
                env.Http.Hidden.Add((string)Fixture("plans")["accounts"]["daily"]["address"]);
                env.Http.SimulationFits = names => names.Count(name => name == "finalize_arena_daily") <= fitting;
                var result = await env.Client.StartDaily();
                Assert.That(result.Phase, Is.EqualTo("delegated"), "fitting " + fitting);
                Assert.That(env.Http.Sent, Is.EqualTo(sent));
                Assert.That(env.Http.Simulations, Is.EqualTo(3 - fitting));
                Assert.That(env.Http.SentTransactions, Has.Count.EqualTo(1));
                Assert.That(Convert.FromBase64String(env.Http.SentTransactions.Single()).Length, Is.LessThanOrEqualTo(SolanaWire.PacketBytes));
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
            }
        }

        [Test]
        public async Task AClaimItsSimulationRejectsStepsDownToTheEntryAlone()
        {
            var env = await Environment.Create(); env.Http.Prepare("daily"); env.Http.IncludeClaims = true;
            env.Http.SimulationFits = names => !names.Contains("claim_daily_prize");
            var result = await env.Client.StartDaily();
            Assert.That(result.Phase, Is.EqualTo("delegated"));
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "enter_arena", "delegate_active_run" }));
            Assert.That(env.Http.Simulations, Is.EqualTo(2));
            Assert.That(env.Http.SentTransactions, Has.Count.EqualTo(1));
        }

        private static async Task<Environment> TodayWithBacklogAndClaims()
        {
            var backlog = Fixture("economy")["cadence"]["backlog"];
            var env = await Environment.Create(); env.Http.Prepare("daily");
            env.Http.Extra.Add(backlog["enteredToday"]); env.Http.Extra.Add(backlog["today"]); env.Http.Extra.AddRange(backlog["dailies"]);
            env.Http.Extra.Add(TestClock.Sysvar((long)Fixture("plans")["inputs"]["now"]));
            env.Http.Extra.Add(backlog["claimDaily"]); env.Http.Extra.Add(backlog["claimBoard"]);
            return env;
        }

        [Test]
        public async Task EveryDistinctSizeIsOfferedAndAClaimSizeOutlastsRejectedFinalizations()
        {
            var env = await TodayWithBacklogAndClaims();
            env.Http.SimulationFits = names => !names.Contains("finalize_arena_daily");
            Assert.That((await env.Client.StartDaily()).Phase, Is.EqualTo("delegated"));
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "claim_daily_prize", "enter_arena", "delegate_active_run" }));
            Assert.That(env.Http.Simulated.Select(names => string.Join(" ", names)), Is.EqualTo(new[] {
                "finalize_arena_daily finalize_arena_daily enter_arena delegate_active_run",
                "finalize_arena_daily enter_arena delegate_active_run",
                "claim_daily_prize enter_arena delegate_active_run" }));
        }

        [Test]
        public async Task ASizeItsPayerCannotFundStepsDownInsteadOfFailingTheEntry()
        {
            var env = await TodayWithBacklogAndClaims();
            env.Http.ActualDeviceBalance = ZKube.Core.Generated.Protocol.SystemAccountRentLamports + 5000UL + 5400UL + 20UL;
            Assert.That((await env.Client.StartDaily()).Phase, Is.EqualTo("delegated"));
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "claim_daily_prize", "enter_arena", "delegate_active_run" }));
            Assert.That(env.Http.Simulated.Select(names => string.Join(" ", names)), Is.EqualTo(new[] {
                "claim_daily_prize enter_arena delegate_active_run" }));
        }

        [Test]
        public async Task ArcadeRecoversWithoutADeviceKeyAndUsesProgramSnapshots()
        {
            var env = await Environment.Create(); env.Native.Seed = (false) ? Enumerable.Repeat((byte)2, 32).ToArray() : null;
            foreach (string mode in new[] { "daily" })
            {
                var state = await env.Client.Inspect();
                Assert.That(state.Phase, Is.EqualTo("delegated"));
                Assert.That(state.Token.State, Is.EqualTo(Convert.FromBase64String((string)env.Http.Row(mode, "playing")["token"]["state"])));
            }
            Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
            Assert.That(env.Http.Sent, Is.Empty); Assert.That(env.Native.KeyLoads, Is.Zero);
        }

        [Test]
        public async Task RerollAcceptanceAndItsRowReturnTheRollupsStatesAndTheCoreAccountsForEachStep()
        {
            foreach (string mode in new[] { "daily" })
            {
                var env = await Environment.Create(); var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                var board = provider.Bind(initial);
                var result = await provider.Submit(board.Accepted, new BoardAction(BoardActionKind.Reroll), default);
                Assert.That(NativeEngine.Summary(result).ActionCounter, Is.EqualTo(1));
                Assert.That(NativeEngine.Summary(result).Phase, Is.EqualTo((byte)CorePhase.AwaitingVrf));
                Assert.That(result.State, Is.EqualTo(new BoardAction(BoardActionKind.Reroll).Play(board.Accepted).Token.State));
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "request_reroll" }));
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
                env.Http.States[mode] = "rerolled";
                var arrived = await provider.ResolveVrf(result, default);
                Assert.That(NativeEngine.Summary(arrived).Phase, Is.EqualTo((byte)CorePhase.Playing));
                Assert.That(arrived.Config, Is.EqualTo(board.Accepted.Config));
                Assert.That(NativeEngine.ObserveVrf(result, arrived).Events.Select(e => e.Kind), Is.EqualTo(new[] { PresentationKind.PreviewChanged }));
                Assert.Throws<NativeEngineException>(() => NativeEngine.ObserveVrf(board.Accepted, arrived), "An action and its row are two steps");
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "request_reroll" }));
            }
        }

        [Test]
        public async Task UncertainActionPreservesJournalAndLocatorAndBlocksAnotherIntent()
        {
            var env = await Environment.Create(); var campaign = await env.Client.Inspect();
            await env.Client.Inspect(); env.Http.Confirmed = false;
            var binding = new RunPresentationBinding(campaign, new ActiveRunReconciler(env.Accounts));
            await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await env.Client.Apply(binding.Accept(campaign), binding, RunClientAction.Reroll));
            Assert.That(await env.Journal.Load(env.Owner), Is.Not.Null);
            await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await env.Client.StartDaily());
            Assert.That(env.Http.Sent.Count, Is.EqualTo(1));
            Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
            env.Http.Confirmed = true;
            var recovered = await env.Client.Recover(binding);
            Assert.That(NativeEngine.Summary(recovered.Token).ActionCounter, Is.EqualTo(1));
            Assert.That(env.Http.Sent.Count, Is.EqualTo(1)); Assert.That(await env.Journal.Load(env.Owner), Is.Null);
        }

        [Test]
        public async Task BoundRecoveryObservesAcceptedActionWithoutResubmitting()
        {
            var env = await Environment.Create(); var initial = await env.Client.Inspect();
            var native = new ActiveRunReconciler(env.Accounts);
            var provider = Provider(env, initial);
            var board = provider.Bind(initial); env.Http.Confirmed = false;
            await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await provider.Submit(board.Accepted, new BoardAction(BoardActionKind.Reroll), default));
            var pending = await env.Journal.Load(env.Owner);
            Assert.That((await env.Journal.Load(env.Owner)).Signature, Is.EqualTo(pending.Signature));
            Assert.That(env.Http.Sent.Count, Is.EqualTo(1));
            env.Http.Confirmed = true;
            var recovered = await provider.Recover(default);
            Assert.That(NativeEngine.Summary(recovered).ActionCounter, Is.EqualTo(1));
            Assert.That(await env.Journal.Load(env.Owner), Is.Null);
            Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
            Assert.That(env.Http.Sent.Count, Is.EqualTo(1));
            var duplicate = await provider.Recover(default);
            Assert.That(duplicate.State, Is.EqualTo(recovered.State));
            Assert.That(env.Http.Sent.Count, Is.EqualTo(1));
        }

        [Test]
        public async Task BoundRecoveryNeverReconcilesAfterTheRunSlotOrOwnerChanges()
        {
            foreach (bool ownerChanges in new[] { false, true })
            {
                var env = await Environment.Create(); var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                var board = provider.Bind(initial); env.Http.Confirmed = false;
                await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await provider.Submit(board.Accepted, new BoardAction(BoardActionKind.Reroll), default));
                string signature = (await env.Journal.Load(env.Owner)).Signature;
                if (ownerChanges)
                {
                    await env.Identity.Disconnect();
                    env.Native.Owner = (string)Fixture("plans")["inputs"]["device"];
                    await env.Identity.Connect();
                }
                else env.Http.ReplaceWithSuccessor(false, true);
                int requests = env.Http.Requests;
                env.Http.Confirmed = true;
                Assert.That(await provider.Recover(default), Is.Null);
                Assert.That((await env.Journal.Load(env.Owner)).Signature, Is.EqualTo(signature));
                Assert.That(env.Http.Sent.Count, Is.EqualTo(1));
                if (ownerChanges) Assert.That(env.Http.Requests, Is.EqualTo(requests));
            }
        }

        [Test]
        public async Task TerminalCommitAndConsumeRequireCopybackAndClearArcadeLocator()
        {
            var env = await Environment.Create(); await env.Client.Inspect();
            var result = await env.Client.FinishAndSettle(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
            Assert.That(result.Marker, Is.Null);
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "finish_run", "commit_run", "consume_arena_run" }));
            Assert.That(await env.Markers.Load(env.Owner), Is.Null);
        }

        [Test]
        public async Task ACommitIsConfirmedWithoutReadingTheRollupsMagicContext()
        {
            var env = await Environment.Create(); await env.Client.Inspect();
            var result = await env.Client.FinishAndSettle(new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts)));
            Assert.That(result.Marker, Is.Null);
            Assert.That(env.Http.Sent, Is.EqualTo(new[] { "finish_run", "commit_run", "consume_arena_run" }));
            var commit = TransactionSignatures.Describe(Convert.FromBase64String(env.Http.SentTransactions[1]));
            Assert.That(commit.Accounts.Any(account => account.Address == PlanningConstants.MagicContext && account.Writable), Is.True, "The commit names the Magic context");
            Assert.That(env.Http.Transport.Requests.Any(request => ((string)request["method"]).StartsWith("get") &&
                request.ToString().Contains(PlanningConstants.MagicContext)), Is.False, "No read names it");
        }

        [Test]
        public async Task ARunPastItsCutoffIsEndedByTheDeadlineRuleThenCommittedAndConsumed()
        {
            foreach (string phase in new[] { "playing", "awaitingVrf" })
                foreach (bool closed in new[] { false, true })
                {
                    var env = await Environment.Create(); env.Http.States["daily"] = phase;
                    var binding = new RunPresentationBinding(await env.Client.Inspect(), new ActiveRunReconciler(env.Accounts));
                    Assert.That(env.Now, Is.LessThan(binding.DeadlineAt));
                    if (closed) env.Now = binding.DeadlineAt;
                    var result = await env.Client.FinishAndSettle(binding);
                    Assert.That(result.Marker, Is.Null, phase);
                    Assert.That(env.Http.Sent, Is.EqualTo(new[] { "finish_run", "commit_run", "consume_arena_run" }), phase);
                    var finish = TransactionSignatures.Describe(Convert.FromBase64String(env.Http.SentTransactions[0])).Instructions
                        .Single(instruction => instruction.ProgramId != PlanningConstants.ComputeBudgetProgram);
                    Assert.That(finish.Data.Length, Is.EqualTo(9));
                    Assert.That(finish.Data[8], Is.EqualTo(closed ? 1 : 0), phase + (closed ? " after the cutoff" : " before it"));
                }
        }

        [Test]
        public async Task ChangedBoardAndChangedRulesAreRejectedBeforeSigning()
        {
            var env = await Environment.Create(); var initial = await env.Client.Inspect();
            var binding = new RunPresentationBinding(initial, new ActiveRunReconciler(env.Accounts));
            env.Http.States["daily"] = "rerolled";
            await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await env.Client.Apply(binding.Accept(initial), binding, RunClientAction.Reroll));
            Assert.That(env.Http.Sent, Is.Empty); Assert.That(env.Native.KeyLoads, Is.Zero);
            env.Http.States["daily"] = "playing"; env.Http.ChangedRules = true;
            var changedRules = await env.Client.Inspect();
            Assert.Throws<InvalidOperationException>(() => binding.Accept(changedRules));
        }


        [Test]
        public async Task StaleTerminalContinueNeverFinishesASuccessorInEitherMode()
        {
            foreach (string mode in new[] { "daily" })
            foreach (bool delegated in new[] { false, true })
            {
                var env = await Environment.Create(); env.Http.States[mode] = "finished";
                var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                env.Http.ReplaceWithSuccessor(false, delegated, mode);
                var result = await provider.FinishAndSettle(default);
                Assert.That(result.Phase, Is.EqualTo("run-unavailable"));
                Assert.That(env.Http.Sent, Is.Empty); Assert.That(env.Native.KeyLoads, Is.Zero);
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
            }
            var switched = await Environment.Create(); switched.Http.States["daily"] = "finished";
            var before = await switched.Client.Inspect();
            var stale = Provider(switched, before);
            await switched.Identity.Disconnect(); int requests = switched.Http.Requests;
            Assert.That((await stale.FinishAndSettle(default)).Phase, Is.EqualTo("identity-changed"));
            Assert.That(switched.Http.Requests, Is.EqualTo(requests)); Assert.That(switched.Http.Sent, Is.Empty);
        }

        [Test]
        public async Task BaseSettlementPayerMatchesAuthorizedSignerAvailability()
        {
            var oracle = Fixture("runs");
            foreach (string condition in new[] { "ready", "missing", "expired", "revoked", "depleted" })
            {
                string mode = "daily";
                var env = await Environment.Create(); env.Http.States[mode] = "finished"; env.Http.Delegated.Remove(mode);
                var state = await env.Client.Inspect();
                var provider = Provider(env, state);
                env.Native.Seed = (condition != "missing") ? Enumerable.Repeat((byte)2, 32).ToArray() : null; env.Http.RevokedSession = condition == "revoked";
                env.Native.AllowCreation = () => true;
                if (condition == "expired") env.Now = env.SessionValidUntil;
                if (condition == "depleted") env.Http.SignerBalance = 0;
                var result = await provider.FinishAndSettle(default);
                Assert.That(result.Phase, Is.EqualTo("consumed"), mode + "/" + condition);
                Assert.That(env.Http.SentFeePayers, Is.EqualTo(new[] { condition == "ready" ? (string)Fixture("plans")["inputs"]["device"] : env.Owner }), mode + "/" + condition);
                string fixture = condition == "ready" ? "deviceConsume" : "ownerConsume";
                ZKube.Integration.Tests.ProgramScenarios.Equivalent(Convert.FromBase64String(env.Http.SentTransactions.Single()), Convert.FromBase64String((string)oracle[fixture][mode]));
                Assert.That(env.Native.OwnerPrompts, Is.EqualTo(condition == "ready" ? 0 : 1));
            }
        }

        [Test]
        public async Task InvalidOrFailedSessionReadsAndExactFeeFailureNeverPromptTheOwnerFallback()
        {
            foreach (string failure in new[] { "malformed", "rpc", "fee" })
            {
                var env = await Environment.Create(); env.Http.States["daily"] = "finished"; env.Http.Delegated.Clear();
                var state = await env.Client.Inspect();
                var provider = Provider(env, state);
                env.Http.MalformedSession = failure == "malformed"; env.Http.FailSessionRead = failure == "rpc";
                if (failure == "fee") env.Http.ActualDeviceBalance = 0;
                if (failure == "malformed") await ZKube.Integration.Tests.AsyncAssert.Throws<FormatException>(async () => await provider.FinishAndSettle(default));
                else if (failure == "rpc") await ZKube.Integration.Tests.AsyncAssert.Throws<IOException>(async () => await provider.FinishAndSettle(default));
                else Assert.That((await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await provider.FinishAndSettle(default))).Result.Outcome, Is.EqualTo(ExecutionOutcome.FeeShortage));
                Assert.That(env.Native.OwnerPrompts, Is.Zero); Assert.That(env.Http.Sent, Is.Empty);
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
                Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
            }
        }

        [Test]
        public async Task MissingTokenCannotHideMalformedFundingOrALocalKeyMismatch()
        {
            foreach (string mode in new[] { "daily" })
            foreach (string malformed in new[] { "key", "owner", "data", "executable", "balance" })
            {
                var env = await Environment.Create(); env.Http.States[mode] = "finished"; env.Http.Delegated.Remove(mode);
                var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                env.Http.RevokedSession = true;
                if (malformed == "key") env.Native.Seed = Enumerable.Repeat((byte)3, 32).ToArray();
                else env.Http.MalformedFunding = malformed;
                await ZKube.Integration.Tests.AsyncAssert.Throws<FormatException>(async () => await provider.FinishAndSettle(default));
                Assert.That(env.Native.OwnerPrompts, Is.Zero, mode + "/" + malformed);
                Assert.That(env.Http.Sent, Is.Empty);
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
                Assert.That(await env.Markers.Load(env.Owner), Is.Not.Null);
            }
        }

        [Test]
        public async Task UncertainConsumptionKeepsOneDeviceSignatureAndNeverFallsBackToOwner()
        {
            foreach (string mode in new[] { "daily" })
            {
                var env = await Environment.Create(); env.Http.States[mode] = "finished"; env.Http.Delegated.Remove(mode);
                var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                env.Http.Confirmed = false;
                var error = await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await provider.FinishAndSettle(default));
                Assert.That(error.Result.Outcome, Is.EqualTo(ExecutionOutcome.Pending));
                string signature = (await env.Journal.Load(env.Owner)).Signature;
                await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await provider.FinishAndSettle(default));
                Assert.That((await env.Journal.Load(env.Owner)).Signature, Is.EqualTo(signature));
                Assert.That(env.Http.Sent.Count, Is.EqualTo(1)); Assert.That(env.Native.OwnerPrompts, Is.Zero);
                env.Http.Confirmed = true;
                await env.Client.Recover(new RunPresentationBinding(initial, new ActiveRunReconciler(env.Accounts)));
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
                Assert.That(env.Http.Sent.Count, Is.EqualTo(1)); Assert.That(env.Native.OwnerPrompts, Is.Zero);
            }
        }

        [Test]
        public async Task DelayedCopybackRechecksSessionBeforeBaseAndNeverConsumesEarly()
        {
            foreach (string mode in new[] { "daily" })
            foreach (bool expire in new[] { false, true })
            {
                var env = await Environment.Create(); env.Http.States[mode] = "finished";
                var initial = await env.Client.Inspect();
                var provider = Provider(env, initial);
                env.Http.CopybackPolls = 5 + TransactionExecutor.PromptChecks;
                env.Http.AfterCopyback = () => { if (expire) env.Now = env.SessionValidUntil; };
                var pending = await ZKube.Integration.Tests.AsyncAssert.Throws<RunExecutionException>(async () => await provider.FinishAndSettle(default));
                Assert.That(pending.Result.Outcome, Is.EqualTo(ExecutionOutcome.Pending));
                string signature = (await env.Journal.Load(env.Owner)).Signature;
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "commit_run" }));
                Assert.That(env.Native.OwnerPrompts, Is.Zero);
                await ZKube.Integration.Tests.AsyncAssert.Throws<InvalidOperationException>(async () => await provider.FinishAndSettle(default));
                Assert.That((await env.Journal.Load(env.Owner)).Signature, Is.EqualTo(signature));
                for (int attempt = 0; attempt < 6 && await env.Journal.Load(env.Owner) != null; attempt++)
                {
                    try { await provider.Recover(default); }
                    catch (RunExecutionException error) { Assert.That(error.Result.Outcome, Is.EqualTo(ExecutionOutcome.Pending)); }
                }
                Assert.That(await env.Journal.Load(env.Owner), Is.Null);
                var result = await provider.FinishAndSettle(default);
                Assert.That(result.Phase, Is.EqualTo("consumed"));
                Assert.That(env.Http.Sent, Is.EqualTo(new[] { "commit_run", "consume_arena_run" }));
                Assert.That(env.Http.CopybackPolls, Is.Zero);
                ZKube.Integration.Tests.ProgramScenarios.Equivalent(Convert.FromBase64String(env.Http.SentTransactions.Last()), Convert.FromBase64String((string)env.Http.Runs[expire ? "ownerConsume" : "deviceConsume"][mode]));
                Assert.That(env.Native.OwnerPrompts, Is.EqualTo(expire ? 1 : 0));
            }
        }

        [Test]
        public async Task MoneyBoardRealmComesFromTheValidatedAccountInEachMode()
        {
            foreach (string mode in new[] { "daily" })
            {
                var env = await Environment.Create(); var observed = await env.Client.Inspect();
                byte expected = (byte)env.Accounts.ActiveRun(observed.Account, env.Owner)["map_id"];
                var native = new ActiveRunReconciler(env.Accounts);
                var binding = new RunPresentationBinding(observed, native);
                var board = Provider(env, observed).Bind(observed);
                Assert.That(binding.RealmId, Is.EqualTo(expected)); Assert.That(board.RealmId, Is.EqualTo(expected));
                CollectionAssert.AreEqual(observed.Token.State, board.Accepted.State);
                Assert.That(env.Http.Sent, Is.Empty);
            }
        }

        private static RunBoardActionProvider Provider(Environment environment, RunClientState initial)
        {
            var binding = new RunPresentationBinding(initial, new ActiveRunReconciler(environment.Accounts));
            var client = environment.Client;
            return new RunBoardActionProvider(binding,
                (accepted, action, row, start, destination, cancellation) => client.Apply(accepted, binding, action, row, start, destination, cancellation),
                cancellation => client.ResolveVrf(binding, cancellation),
                cancellation => client.Recover(binding, cancellation),
                cancellation => client.FinishAndSettle(binding, cancellation));
        }

        private sealed class Environment
        {
            public string Owner;
            public AccountBindings Accounts;
            public RunStateStore Markers;
            public TransactionJournal Journal;
            public TestNative Native;
            public ClientIdentity Identity;
            public long Now, SessionValidUntil;
            public Http Http;
            public RunClient Client;
            public TestMemory Storage;
            public static async Task<Environment> Create()
            {
                var value = new Environment(); var plans = Fixture("plans");
                string idl = ZKube.Integration.Tests.TestBootstrap.ProtocolJson;
                var protocol = new ProtocolBindings(idl); var tokens = new SessionTokenBindings(ZKube.Integration.Tests.TestBootstrap.TokenJson);
                value.Owner = (string)plans["inputs"]["owner"];
                value.Accounts = new AccountBindings(idl, Protocol.PlayerStateAccountVersion, Protocol.ProtocolAccountVersion);
                var planner = new TransactionPlanner(protocol, tokens); var storage = new TestMemory(); value.Storage = storage;
                value.Journal = new TransactionJournal(storage); value.Markers = new RunStateStore(storage, value.Accounts);
                value.Native = new TestNative { Owner = value.Owner, AllowSigning = true, Seed = Enumerable.Repeat((byte)2, 32).ToArray() };
                var wallet = new WalletClient(value.Native); var identity = new ClientIdentity(wallet); value.Identity = identity; await identity.Connect();
                value.Http = new Http(protocol, plans, Fixture("runs"));
                var rpc = new SolanaRpcTransport(value.Http.Transport, "https://base.invalid/", "https://router.invalid/", value.Http.Genesis, protocol.ProgramId);
                var records = new SessionRecordStore(storage, tokens, protocol.ProgramId);
                var decoded = tokens.Decode(Envelope(plans["accounts"]["session"]));
                value.SessionValidUntil = decoded.ValidUntil; value.Now = (long)plans["inputs"]["now"];
                await ZKube.Integration.Tests.TestBootstrap.SeedSession(records, value.Owner, (string)plans["inputs"]["device"], (string)plans["accounts"]["session"]["address"], decoded.ValidUntil);
                Func<long> now = () => value.Now;
                var persistence = new RunPersistence(value.Markers);
                var reconciler = new ExecutionReconciler(protocol, value.Accounts, tokens, records, planner, rpc, _ => Task.CompletedTask, persistence.Accept);
                var executor = new TransactionExecutor(planner, rpc, wallet, value.Journal) { PromptEvery = TimeSpan.FromMilliseconds(2) };
                value.Client = new RunClient(identity, new SessionAccess(wallet, records, tokens, rpc, protocol.ProgramId, now), value.Accounts,
                    planner, rpc, value.Markers, new RunRecovery(protocol.ProgramId, PlanningConstants.DelegationProgram, value.Accounts),
                    value.Journal, executor, reconciler, now, protocol);
                return value;
            }
        }
        private sealed class Http
        {
            public readonly TestHttp Transport;

            public readonly JObject Runs;
            private readonly JObject plans;
            private readonly ProtocolBindings protocol;
            public readonly Dictionary<string,string> States = new Dictionary<string,string> { ["daily"] = "playing" };
            public readonly HashSet<string> Delegated = new HashSet<string> { "daily" };
            public readonly List<string> Sent = new List<string>();
            public readonly List<string> SentFeePayers = new List<string>();
            public readonly List<string> SentTransactions = new List<string>();
            public int Requests;
            public bool Confirmed = true;
            public bool FailedOnChain, SuppressSendEffects, FailObservation;
            public ulong BlockHeight = 10000;
            public bool ChangedRules;
            public bool FailClaims;
            public bool AdvancePendingVrf, ConsumeAfterAction;
            public bool SuccessorAfterConsume;
            public bool RevokedSession, MalformedSession, FailSessionRead;
            public string MalformedFunding;
            public ulong ActualDeviceBalance = 1000000000;
            public int CopybackPolls; public Action AfterCopyback;
            private string commitWaiting, successorMode = "daily";
            private bool successorVisible, successorOpening;
            public ulong SignerBalance = 1000000000;
            public string Genesis = (string)Fixture("transport")["inputs"]["expectedGenesis"];
            private JToken player;
            public Http(ProtocolBindings protocol, JObject plans, JObject runs) { Transport = new TestHttp { Reply = Respond }; this.protocol = protocol; this.plans = plans; Runs = runs; player = runs["player"]; }
            public bool IncludeClaims;
            public readonly List<JToken> Extra = new List<JToken>();
            public readonly HashSet<string> Hidden = new HashSet<string>();
            public Func<string[], bool> SimulationFits;
            public int Simulations;
            public readonly List<string[]> Simulated = new List<string[]>();
            public void Prepare(string mode) { player = Runs["initialPlayers"][mode]; States["daily"] = null; Delegated.Clear(); }
            public void ReplaceWithSuccessor(bool opening, bool delegated, string mode = "daily")
            {
                States[mode] = null; successorMode = mode; player = Runs["successors"][mode]["player"]; Delegated.Remove(mode);
                successorVisible = true; successorOpening = opening;
                if (delegated) Delegated.Add(mode + "-next"); else Delegated.Remove(mode + "-next");
            }
            public JToken Row(string mode, string state) => ChangedRules && mode == "daily" && state == "playing" ? Runs["rulesChanged"] :
                Runs["cases"].Single(row => (string)row["id"] == "active-" + mode + "-" + state);
            private string Mode(string address) => (string)Runs["successor"]["address"] == address ? successorMode + "-next" :
                (string)Row("daily", "playing")["address"] == address ? "daily" : "daily";
            private JToken Account(string address)
            {
                if (address == (string)plans["accounts"]["session"]["address"])
                {
                    if (FailSessionRead) throw new IOException("Synthetic session read unavailable");
                    if (RevokedSession) return JValue.CreateNull();
                }
                if (Hidden.Contains(address)) return JValue.CreateNull();
                JToken source = Extra.FirstOrDefault(row => (string)row["address"] == address) ??
                    (address == (string)player["address"] ? player : ((JObject)plans["accounts"]).Properties().Where(property => property.Name != "expiredSession").Select(property => property.Value).SingleOrDefault(row => (string)row["address"] == address));
                if (IncludeClaims && source == null) source = plans["boards"].SelectMany(b => new[] { b["envelope"], b["daily"] })
                    .FirstOrDefault(b => b.Type == JTokenType.Object && (string)b["address"] == address);
                foreach (string mode in new[] { "daily" })
                    if (address == (string)Row(mode, "playing")["address"])
                    {
                        source = States[mode] == null ? null : Row(mode, States[mode]);
                        if (AdvancePendingVrf && States[mode] == "awaitingVrf") States[mode] = "rerolled";
                    }
                if (address == (string)Runs["successor"]["address"] && successorVisible) source = successorOpening && successorMode == "daily" ? Runs["successorPrepared"] : Runs["successors"][successorMode]["run"];
                if (source != null) return new JObject { ["owner"] = MalformedSession && address == (string)plans["accounts"]["session"]["address"] ? PlanningConstants.SystemProgram : source["owner"], ["executable"] = false, ["lamports"] = 1000000000,
                    ["data"] = new JArray(source["data"], "base64") };
                if (address == (string)plans["inputs"]["device"]) return new JObject {
                    ["owner"] = MalformedFunding == "owner" ? protocol.ProgramId : PlanningConstants.SystemProgram,
                    ["executable"] = MalformedFunding == "executable",
                    ["lamports"] = MalformedFunding == "balance" ? 9007199254740992UL : SignerBalance,
                    ["data"] = new JArray(MalformedFunding == "data" ? "AA==" : "", "base64") };
                return JValue.CreateNull();
            }
            private async Task<JToken> Respond(Uri endpoint, JObject request, CancellationToken cancellation)
            {
                await Task.Yield(); cancellation.ThrowIfCancellationRequested(); Requests++; JToken result;
                JObject Context(JToken value) => TestHttp.Context(value, 10000);

                if (FailObservation && new[] { "getDelegationStatus", "getAccountInfo", "getMultipleAccounts" }.Contains((string)request["method"]))
                    throw new IOException("Synthetic post-confirmation observation unavailable");
                switch ((string)request["method"])
                {
                    case "getGenesisHash": result = new JValue(Genesis); break;
                    case "getAccountInfo": result = Context(Account((string)request["params"][0])); break;
                    case "getMultipleAccounts":
                        if (FailClaims && request["params"][0].Count() > 3 && !request["params"][0].Values<string>().Contains((string)player["address"]))
                            throw new IOException("Synthetic optional board batch unavailable");
                        result = Context(new JArray(request["params"][0].Values<string>().Select(Account))); break;
                    case "getMinimumBalanceForRentExemption": result = new JValue(ZKube.Core.Generated.Protocol.SystemAccountRentLamports); break;
                    case "getDelegationStatus":
                        string requestedMode = Mode((string)request["params"][0]);
                        if (commitWaiting == requestedMode && CopybackPolls > 0 && --CopybackPolls == 0)
                        { Delegated.Remove(commitWaiting); commitWaiting = null; AfterCopyback?.Invoke(); }
                        bool delegated = Delegated.Contains(requestedMode);
                        result = new JObject { ["isDelegated"] = delegated, ["fqdn"] = delegated ? "https://er.invalid/" : null }; break;
                    case "getIdentity": result = new JObject { ["identity"] = plans["inputs"]["validator"], ["fqdn"] = "https://er.invalid/" }; break;
                    case "getLatestBlockhash": result = Context(new JObject { ["blockhash"] = plans["inputs"]["blockhash"], ["lastValidBlockHeight"] = 11000 }); break;
                    case "getFeeForMessage":
                        var quoted = Convert.FromBase64String((string)request["params"][0]);
                        var budget = TransactionSignatures.Describe(SolanaWire.UnsignedTransaction(quoted))
                            .Instructions.SingleOrDefault(ix => ix.ProgramId == PlanningConstants.ComputeBudgetProgram && ix.Data[0] == 2)?.Data;
                        result = Context(new JValue(5000UL + (budget == null ? 0UL : BitConverter.ToUInt32(budget, 1) * (ulong)PlanningConstants.ComputeUnitPrice / 1000000UL))); break;
                    case "getBalance": result = Context(new JValue((string)request["params"][0] == (string)plans["inputs"]["device"] ? ActualDeviceBalance : 1000000000UL)); break;
                    case "simulateTransaction":
                        Simulations++;
                        var simulated = TransactionSignatures.Describe(Convert.FromBase64String((string)request["params"][0])).Instructions
                            .Where(ix => ix.ProgramId == protocol.ProgramId).Select(ix => protocol.DecodeInstruction(ix).Name).ToArray();
                        Simulated.Add(simulated);
                        result = Context(new JObject { ["err"] = SimulationFits == null || SimulationFits(simulated) ? null :
                            new JObject { ["InstructionError"] = new JArray(2, "ComputationalBudgetExceeded") }, ["logs"] = new JArray(), ["unitsConsumed"] = 1 }); break;
                    case "sendTransaction":
                        byte[] bytes = Convert.FromBase64String((string)request["params"][0]);
                        SentTransactions.Add(Convert.ToBase64String(bytes));
                        SentFeePayers.Add(TransactionSignatures.Describe(bytes).FeePayer);
                        foreach (var instruction in TransactionSignatures.Describe(bytes).Instructions.Where(ix => ix.ProgramId == protocol.ProgramId))
                        {
                            var decoded = protocol.DecodeInstruction(instruction); Sent.Add(decoded.Name);
                            if (decoded.Name == "claim_daily_prize" || decoded.Name == "prepare_arena_daily" || decoded.Name == "finalize_arena_daily") continue;
                            if (SuppressSendEffects) continue;
                            string mode = Mode(decoded.Accounts[decoded.Name == "delegate_active_run" ? "pda" : "active_run"]);
                            if (decoded.Name == "enter_arena") { States[mode] = "prepared"; player = Runs["preparedPlayers"][mode]; }
                            if (decoded.Name == "delegate_active_run") Delegated.Add(mode);
                            if (decoded.Name == "request_vrf") States[mode] = "playing";
                            if (decoded.Name == "request_reroll") States[mode] = "awaitingVrf";
                            if (decoded.Name == "request_reroll" && ConsumeAfterAction)
                                ReplaceWithSuccessor(false, true, mode);
                            if (decoded.Name == "finish_run") States[mode] = "finished";
                            if (decoded.Name == "commit_run") { if (CopybackPolls > 0) commitWaiting = mode; else Delegated.Remove(mode); }
                            if (decoded.Name.StartsWith("consume_", StringComparison.Ordinal))
                            { if (Delegated.Contains(mode)) throw new InvalidOperationException("Consumed before copy-back"); if (SuccessorAfterConsume) ReplaceWithSuccessor(true, true, mode); else { States[mode] = null; player = Runs["consumedPlayers"][mode]; } }
                        }
                        result = new JValue(TransactionSignatures.ValidateFullySigned(bytes)); break;
                    case "getSignatureStatuses": result = Context(new JArray { Confirmed ? new JObject { ["slot"] = 9999, ["confirmationStatus"] = "confirmed", ["err"] = FailedOnChain ? new JObject { ["InstructionError"] = new JArray(0, "InvalidArgument") } : null } : JValue.CreateNull() }); break;
                    case "getBlockHeight": result = new JValue(BlockHeight); break;
                    default: throw new InvalidOperationException("Unexpected offline RPC " + request["method"]);
                }
                return result;
            }
        }
    }
}
