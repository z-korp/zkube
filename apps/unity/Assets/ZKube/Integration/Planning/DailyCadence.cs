using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ZKube.Core;
using ZKube.Core.Generated;

namespace ZKube.Integration.Planning
{
    public sealed class CadenceStep
    {
        public uint Day { get; }
        public uint Following { get; }
        public uint RetainedRows { get; }
        public CadenceStep(uint day, uint following, uint retainedRows)
        {
            if (following <= day) throw new ArgumentException("A Daily finalizes into a later Daily");
            if (retainedRows > 2 * Protocol.ArenaBoardCapacity) throw new ArgumentOutOfRangeException(nameof(retainedRows));
            Day = day; Following = following; RetainedRows = retainedRows;
        }
        public ulong WorstCaseUnits => Protocol.FinalizationBaseUnits + Protocol.FinalizationRowUnits * RetainedRows;
    }

    public static class DailyCadence
    {
        public const int MaximumSteps = 2;

        public static uint RetainedRows(JObject daily) =>
            Math.Min((uint)daily["score_qualified_players"], Protocol.ArenaBoardCapacity) +
            Math.Min((uint)daily["theme_qualified_players"], Protocol.ArenaBoardCapacity);

        public static uint ComputeLimit(IEnumerable<CadenceStep> steps) =>
            checked((uint)(Protocol.FinalizationFollowingReserveUnits + steps.Aggregate(0UL, (sum, step) => sum + step.WorstCaseUnits)));

        public static IReadOnlyList<CadenceStep> Affordable(IEnumerable<CadenceStep> steps)
        {
            var kept = new List<CadenceStep>();
            foreach (var step in steps)
            {
                if (ComputeLimit(kept.Append(step)) > Protocol.TransactionComputeUnits) break;
                kept.Add(step);
            }
            return kept.AsReadOnly();
        }

        public static bool Finalized(JObject daily) => (long)daily["finalized_at"] != 0;

        public static bool WindowDone(JObject daily, long now)
        {
            long closes = (long)NativeEngine.Daily((uint)daily["day_id"]).FreezesAt;
            bool resolved = checked((ulong)daily["entries_scored"] + (ulong)daily["entries_expired"]) == (ulong)daily["entries_paid"];
            return now >= closes && (resolved || now >= checked(closes + (long)Protocol.RunRecoverySeconds));
        }

        public static bool Finalizable(JObject daily, long now) =>
            !Finalized(daily) && (bool)daily["predecessor_rollover_applied"] && WindowDone(daily, now);

        public static ulong Pool(JObject daily)
        {
            var ledger = daily["ledger"];
            var value = new System.Numerics.BigInteger((ulong)ledger["seeded_lamports"]) + (ulong)ledger["entry_lamports"] +
                (ulong)ledger["rollover_in_lamports"] - (ulong)ledger["payout_lamports"] - (ulong)ledger["rollover_out_lamports"];
            if (value < 0 || value > ulong.MaxValue) throw new FormatException("Daily ledger available pool is invalid");
            return (ulong)value;
        }

        public static ulong Forwarded(JObject daily)
        {
            if (Finalized(daily)) return 0;
            ulong pool = Pool(daily), paid = 0;
            var pools = NativeEngine.BoardPools(pool, (uint)daily["theme_qualified_players"]);
            foreach (var (offset, qualified) in new[] { (0, (uint)daily["score_qualified_players"]), (8, (uint)daily["theme_qualified_players"]) })
            {
                ulong board = NativeWire.Read(pools, offset, 8);
                var width = NativeEngine.BoardWidth(board, qualified);
                uint paying = Math.Min(checked((uint)NativeWire.Read(width, 0, 4)), Protocol.ArenaBoardCapacity);
                var denominator = NativeWire.Bytes(width, 4, 16);
                for (uint rank = 1; rank <= paying; rank++) paid = checked(paid + NativeEngine.PayoutForRank(board, denominator, rank));
            }
            return checked(pool - paid + (ulong)daily["ledger"]["next_pot_lamports"]);
        }

        public static ulong Pot(JObject daily, JObject predecessor)
        {
            ulong own = daily == null ? 0 : Pool(daily);
            bool waiting = predecessor != null && !Finalized(predecessor) &&
                (daily == null || !(bool)daily["predecessor_rollover_applied"]);
            return waiting ? checked(own + Forwarded(predecessor)) : own;
        }
    }
}
