using static ZKube.Core.Tests.NativeFixtures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ZKube.Core.Generated;

namespace ZKube.Core.Tests
{
    public sealed class NativeEngineTests
    {
        [Serializable] public sealed class LadderFixture { public string coreVersion; public LadderVector[] vectors; }
        [Serializable] public sealed class LadderVector { public uint qualifiedEntrants; public uint rank; public uint points; }
        [Serializable] public sealed class GameFixture { public PhaseOne phase1Core; }
        [Serializable] public sealed class PhaseOne { public Draw dailyPairDraw; public Split dailyBoardSplit; public Payout rankPayout; }
        [Serializable] public sealed class Draw { public uint startsDay; public uint[] pairIndicesByDay; }
        [Serializable] public sealed class Split { public ulong poolLamports; public uint themeQualifiedWinners; public ulong scoreLamports; public ulong themeLamports; }
        [Serializable] public sealed class Payout { public ulong poolLamports; public uint qualifiedWinners; public ulong entryPriceLamports; public uint winnerCount; public ulong paidLamports; public ulong rolloverLamports; public ulong[] payoutsLamports; }

        private static string FixturePath(string file) => Path.GetFullPath(Path.Combine(Application.dataPath, "../../../fixtures", file));
        private static T Read<T>(string file) => JsonUtility.FromJson<T>(File.ReadAllText(FixturePath(file)));
        private static byte[] Hex(string value)
        {
            if (value == null || value.Length % 2 != 0) throw new ArgumentException("Invalid hex");
            var result = new byte[value.Length / 2];
            for (int i = 0; i < result.Length; i++) result[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
            return result;
        }

        public static IEnumerable<TestCaseData> Cases()
        {
            var fixture = NativeFixtures.Data;
            Assert.AreEqual(1, fixture.schemaVersion);
            var names = new HashSet<string>(fixture.cases.Select(c => c.name));
            foreach (var realm in Protocol.Realms)
                foreach (var mode in new[] { "campaign", "daily" })
                    Assert.IsTrue(names.Contains("realm-" + realm.MapId + "-" + mode), "Missing published realm/mode coverage");
            foreach (var required in new[] {
                "Hammer-perfect-clear-continuation", "Totem-perfect-clear-continuation", "Wave-perfect-clear-continuation",
                "move-perfect-clear-grant", "move-perfect-clear-cap", "Hammer-perfect-clear-cap",
                "score-latch", "shape-latch", "blow-latch", "all-star-completion",
                "accepted-reroll-deadline", "move-budget-exhaustion", "blocked-eleventh-row"
            }) Assert.IsTrue(names.Contains(required), "Missing native scenario: " + required);
            foreach (var trajectory in fixture.cases) yield return new TestCaseData(trajectory).SetName("NativeParity_" + trajectory.name);
        }

        [TestCaseSource(nameof(Cases))]
        public void ActualManagedNativeCallsMatchEveryTransitionAndTrace(Trajectory trajectory)
        {
            var config = Hex(trajectory.configHex);
            var state = Hex(trajectory.initialStateHex);
            foreach (var step in trajectory.steps)
            {
                var request = Hex(step.requestHex);
                if (step.operation == NativeOperation.BuildConfig)
                    CollectionAssert.AreEqual(request, BuildConfigRequest.Decode(request).Encode(), "Generated config request round-trip");
                var actual = NativeEngine.Call(step.operation, request);
                CollectionAssert.AreEqual(Hex(step.responseHex), actual, trajectory.name + " operation " + step.operation);
                if (step.operation == NativeOperation.Reconcile) CollectionAssert.AreEqual(state, actual);
                if (step.operation >= NativeOperation.ApplyVrf && step.operation <= NativeOperation.Finish)
                {
                    var result = RunTransition.Decode(config, actual);
                    if (step.operation == NativeOperation.ApplyVrf)
                        CollectionAssert.AreEqual(actual, NativeEngine.Call(NativeOperation.ObserveVrf,
                            NativeRequest.ObserveVrf(config, state, result.Token.State)), trajectory.name + ": an unseen VRF is observed as it was applied");
                    else Assert.Throws<NativeEngineException>(() => NativeEngine.ObserveVrf(new CoreRunToken(config, state), result.Token),
                        trajectory.name + ": an action is not a VRF application");
                    {
                        var before = NativeEngine.Summary(state).Grid;
                        var rendered = PresentationTrace.ProjectBoard(before, result.Events);
                        CollectionAssert.AreEqual(NativeEngine.Summary(result.Token).Grid, rendered,
                            trajectory.name + ": explicit presentation facts must end at the native board");
                    }
                    state = result.Token.State;
                }
            }
            CollectionAssert.AreEqual(Hex(trajectory.finalStateHex), state);
            CollectionAssert.AreEqual(Hex(trajectory.finalReplayHex), NativeEngine.Summary(state).ReplayHash);
        }

        [Test] public void CampaignAndDailyQueriesUseTheRustProgressionAndCatalogOwners()
        {
            foreach (var vector in NativeFixtures.Data.campaignBoundary)
            {
                var actual = NativeEngine.Call(vector.operation, Hex(vector.requestHex));
                CollectionAssert.AreEqual(Hex(vector.responseHex), actual);
                if (vector.operation == NativeOperation.CampaignProgress)
                    CollectionAssert.AreEqual(actual.Take(100), CampaignProgressSummary.Decode(actual).Stars);
                if (vector.operation == NativeOperation.CampaignRules)
                    CollectionAssert.AreEqual(actual, BuildConfigRequest.Decode(actual).Encode());
            }
            var invalid = new byte[100]; invalid[99] = 4;
            Assert.That(Assert.Throws<NativeEngineException>(() => NativeEngine.CampaignProgress(invalid)).Status,
                Is.EqualTo(NativeStatus.InvalidEncoding));
            var playing = NativeEngine.Initialize(NativeEngine.CampaignRules(1, 1));
            Assert.That(Assert.Throws<NativeEngineException>(() => NativeEngine.RecordLocalCampaignResult(new byte[100], 1, 1, playing)).Status,
                Is.EqualTo(NativeStatus.InvalidEncoding));
        }

        [Test] public void BoardOrderingUsesTheCoreAtMetricAndTimestampBounds()
        {
            byte[] a = new byte[32], b = new byte[32]; for (int i = 0; i < b.Length; i++) b[i] = 255;
            Assert.AreEqual(-1, NativeEngine.CompareBoardEntries(ulong.MaxValue, long.MaxValue, b, 0, long.MinValue, a));
            Assert.AreEqual(-1, NativeEngine.CompareBoardEntries(1, long.MinValue, b, 1, long.MaxValue, a));
            Assert.AreEqual(-1, NativeEngine.CompareBoardEntries(1, 1, a, 1, 1, b));
            Assert.AreEqual(0, NativeEngine.CompareBoardEntries(1, 1, a, 1, 1, a));
        }

        [Test] public void DailyWindowUsesTheCoreAcrossTheFullDayRange()
        {
            foreach (var vector in NativeFixtures.Data.dailyBoundary)
            {
                var expected = DailyInfo.Decode(Hex(vector.responseHex));
                var actual = NativeEngine.Daily(vector.day);
                Assert.That(actual.OpensAt, Is.EqualTo(expected.OpensAt));
                Assert.That(actual.FreezesAt, Is.EqualTo(expected.FreezesAt));
                Assert.That(actual.Realm, Is.EqualTo(expected.Realm));
                Assert.That(actual.Kind, Is.EqualTo(expected.Kind));
                Assert.That(actual.Value, Is.EqualTo(expected.Value));
            }
        }

        [Test] public void EveryDayRunsFromSevenUtcToSevenUtc()
        {
            foreach (uint day in new uint[] { 0, 1, 20705, uint.MaxValue })
            {
                long opens = (long)NativeEngine.Daily(day).OpensAt;
                Assert.That(opens % 86400, Is.EqualTo(7 * 3600));
                Assert.That(NativeEngine.DayAt(opens), Is.EqualTo(day));
                Assert.That(NativeEngine.DayAt(opens + 86399), Is.EqualTo(day));
                if (day > 0) Assert.That(NativeEngine.DayAt(opens - 1), Is.EqualTo(day - 1));
                if (day < uint.MaxValue) Assert.That(NativeEngine.DayAt(opens + 86400), Is.EqualTo(day + 1));
            }
            Assert.That(NativeEngine.DayAt(1790924400), Is.EqualTo(NativeEngine.DayAt(1790924399) + 1));
            foreach (long outside in new[] { -1L, 0L, 7 * 3600 - 1L, long.MaxValue })
                Assert.Throws<NativeEngineException>(() => NativeEngine.DayAt(outside));
        }

        [Test] public void RemainingNativeQueriesMatchRustFixtureVectors()
        {
            foreach (var vector in NativeFixtures.Data.protocolQueries)
                CollectionAssert.AreEqual(Hex(vector.responseHex), NativeEngine.Call(vector.operation, Hex(vector.requestHex)));
        }

        [Test] public void LocalRowRandomnessMatchesRustForSavedSeedsAndCounterBounds()
        {
            foreach (var vector in NativeFixtures.Data.localRandomness)
                CollectionAssert.AreEqual(Hex(vector.outputHex), NativeEngine.LocalRowRandomness(Hex(vector.seedHex), vector.counter));
            Assert.Throws<ArgumentException>(() => NativeEngine.LocalRowRandomness(new byte[33], 1));
            var error = Assert.Throws<NativeEngineException>(() => NativeEngine.Call(NativeOperation.LocalRowRandomness,
                NativeRequest.LocalRowRandomness(Seed: new byte[32], SeedLength: 33, Counter: 1)));
            Assert.That(error.Status, Is.EqualTo(NativeStatus.InvalidEncoding));
        }

        [Test]
        public void PerfectClearFactsDecodeFromActualNativeMovesAndBonusesAtAndBelowTheCap()
        {
            foreach (var scenario in new[] {
                ("move-perfect-clear-grant", true), ("move-perfect-clear-cap", false),
                ("Hammer-perfect-clear-continuation", true), ("Hammer-perfect-clear-cap", false)
            })
            {
                var trajectory = NativeFixtures.Data.cases.Single(c => c.name == scenario.Item1);
                var action = trajectory.steps.First(s => s.operation == NativeOperation.PlayMove || s.operation == NativeOperation.ApplyBonus);
                var traced = RunTransition.Decode(Hex(trajectory.configHex), NativeEngine.Call(action.operation, Hex(action.requestHex)));
                var fact = traced.Events.Single(e => e.Kind == PresentationKind.PerfectClear);
                Assert.AreEqual(scenario.Item2 ? 1 : 0, fact.Payload.Single());
                CollectionAssert.AreEqual(NativeEngine.Summary(traced.Token).Grid,
                    PresentationTrace.ProjectBoard(NativeEngine.Summary(Hex(trajectory.initialStateHex)).Grid, traced.Events));
                Assert.AreEqual(scenario.Item2 ? 2 : 3, NativeEngine.Summary(traced.Token).RerollCharges);
            }
            var malformed = new byte[10];
            NativeWire.Write(malformed, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(malformed, 2, 4, 1);
            malformed[6] = (byte)PresentationKind.PerfectClear;
            NativeWire.Write(malformed, 7, 2, 1); malformed[9] = 2;
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(malformed));
        }

        [Test]
        public void ManagedTypedWrappersUseTheSameConfigAndTokenContract()
        {
            var realm = Protocol.Realms[7];
            var config = new BuildConfigRequest {
                RulesHash = Enumerable.Repeat((byte)8, 32).ToArray(), InitialReplay = Enumerable.Repeat((byte)9, 32).ToArray(),
                MaxMoves = checked((ushort)Protocol.DailyMaxMoves), BonusType = (byte)realm.GuardianAndHeight[0],
                Trigger = (byte)realm.GuardianAndHeight[1], TriggerThreshold = realm.GuardianAndHeight[2],
                StartingHeight = (byte)realm.GuardianAndHeight[3], TierPolicy = 1,
                ObjectiveKind = Protocol.DailyThemes[8][0], ObjectiveValue = Protocol.DailyThemes[8][1]
            };
            var token = NativeEngine.Initialize(config);
            Assert.AreEqual(CorePhase.AwaitingVrf, (CorePhase)NativeEngine.Summary(token).Phase);
            token = NativeEngine.ApplyVrf(token, 1, Enumerable.Repeat((byte)8, 32).ToArray()).Token;
            var summary = NativeEngine.Summary(token);
            Assert.AreEqual(CorePhase.Playing, (CorePhase)summary.Phase);
            Assert.AreEqual(0, summary.BonusCharges);
            Assert.AreEqual(1, summary.RerollCharges);
            token = NativeEngine.RequestReroll(token, 0).Token;
            Assert.AreEqual(1, NativeEngine.Summary(token).ActionCounter);
            token = NativeEngine.Finish(token, 4).Token;
            Assert.AreEqual(1, NativeEngine.Summary(token).ScoreEligible);
            Assert.AreEqual(4, NativeEngine.Summary(token).EndReason);
        }

        [Test]
        public void ManagedBoundaryRejectsBadInputsWithoutPublishingPartialBytes()
        {
            var request = NativeRequest.Daily(Day: 42);
            request[0] = 255;
            Assert.AreEqual(NativeStatus.UnsupportedVersion, Assert.Throws<NativeEngineException>(
                () => NativeEngine.Call(NativeOperation.Daily, request)).Status);
            request[0] = (byte)NativeSchema.AbiVersion;
            Assert.AreEqual(NativeStatus.InvalidLength, Assert.Throws<NativeEngineException>(
                () => NativeEngine.Call(NativeOperation.Daily, request.Take(request.Length - 1).ToArray())).Status);
            Assert.AreEqual(NativeStatus.UnknownOperation, Assert.Throws<NativeEngineException>(
                () => NativeEngine.Call(uint.MaxValue, request)).Status);
            Assert.Throws<ArgumentNullException>(() => NativeEngine.Call(NativeOperation.Daily, null));
            Assert.Throws<ArgumentException>(() => NativeRequest.Summary(State: new byte[3]));
            Assert.Throws<ArgumentException>(() => BuildConfigRequest.Decode(new byte[NativeSchema.RunConfigLength]));
            var configRequest = new BuildConfigRequest().Encode();
            configRequest[0] ^= 0x80;
            Assert.Throws<ArgumentException>(() => BuildConfigRequest.Decode(configRequest));
        }

        [Test]
        public void InvalidActionOrderAndCorruptTokensPreserveCallerState()
        {
            var fixture = NativeFixtures.Data.cases.First(c => c.origin == "opening");
            var token = new CoreRunToken(Hex(fixture.configHex), Hex(fixture.initialStateHex));
            token = NativeEngine.ApplyVrf(token, 1, Enumerable.Repeat((byte)1, 32).ToArray()).Token;
            var before = (byte[])token.State.Clone();
            var error = Assert.Throws<NativeEngineException>(() => NativeEngine.RequestReroll(token, 999));
            Assert.AreEqual(NativeStatus.InvalidActionOrder, error.Status);
            CollectionAssert.AreEqual(before, token.State);
            token.State[0] = 255;
            error = Assert.Throws<NativeEngineException>(() => NativeEngine.Summary(token));
            Assert.AreEqual(NativeStatus.InvalidEncoding, error.Status);
        }

        [Test]
        public void IntegerProtocolQueriesMatchCommittedGoldenFixtures()
        {
            var ladder = Read<LadderFixture>("ladder-points.json");
            foreach (var vector in ladder.vectors)
                Assert.AreEqual(vector.points, NativeEngine.LadderPoints(vector.qualifiedEntrants, vector.rank));
            var core = Read<GameFixture>("game-parity.json").phase1Core;
            var pools = NativeEngine.BoardPools(core.dailyBoardSplit.poolLamports, core.dailyBoardSplit.themeQualifiedWinners);
            Assert.AreEqual(core.dailyBoardSplit.scoreLamports, NativeWire.Read(pools, 0, 8));
            Assert.AreEqual(core.dailyBoardSplit.themeLamports, NativeWire.Read(pools, 8, 8));
            var payout = core.rankPayout;
            Assert.AreEqual(Protocol.EntryLamports, payout.entryPriceLamports);
            var width = NativeEngine.BoardWidth(payout.poolLamports, payout.qualifiedWinners);
            Assert.AreEqual(payout.winnerCount, NativeWire.Read(width, 0, 4));
            var denominator = NativeWire.Bytes(width, 4, 16);
            ulong paid = 0;
            for (uint rank = 1; rank <= payout.winnerCount; rank++)
            {
                var amount = NativeEngine.PayoutForRank(payout.poolLamports, denominator, rank);
                Assert.AreEqual(payout.payoutsLamports[rank - 1], amount);
                paid += amount;
            }
            Assert.AreEqual(payout.paidLamports, paid);
            Assert.AreEqual(payout.rolloverLamports, payout.poolLamports - paid);

        }

        [Test]
        public void TraceDecoderRejectsUnknownTruncatedAndTrailingPayloads()
        {
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(Array.Empty<byte>()));
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(new byte[] { (byte)(NativeSchema.AbiVersion + 1), 0, 0, 0, 0, 0 }));
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(new byte[] { (byte)NativeSchema.AbiVersion, 0, 1, 0, 0, 0, 255, 1, 0, 0 }));
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(new byte[] { (byte)NativeSchema.AbiVersion, 0, 1, 0, 0, 0, 7, 1, 0 }));
            Assert.Throws<ArgumentException>(() => PresentationTrace.Decode(new byte[] { (byte)NativeSchema.AbiVersion, 0, 0, 0, 0, 0, 0 }));
        }
    }
}
