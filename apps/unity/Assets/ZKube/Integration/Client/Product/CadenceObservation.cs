using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Client
{
    public sealed class CadenceObservation
    {
        public uint? PrepareDay { get; private set; }
        public IReadOnlyList<CadenceStep> Steps { get; private set; } = Array.Empty<CadenceStep>();
        public ulong Slot { get; private set; }

        public static async Task<CadenceObservation> Read(AccountBindings accounts, TransactionPlanner addresses,
            SolanaRpcTransport rpc, JObject protocol, uint day, ulong? minContextSlot, CancellationToken token)
        {
            var result = new CadenceObservation { Slot = minContextSlot ?? 0 };
            if (protocol == null || (uint)protocol["launch_day_id"] == 0) return result;
            uint newest = (uint)protocol["last_prepared_day"];
            if (newest < day) result.PrepareDay = day;
            uint first = Math.Max((uint)protocol["launch_day_id"], checked((uint)protocol["last_daily_id"] + 1));
            var waiting = new List<(JObject Daily, long? ChainNow)>();
            int perBatch = SolanaRpcTransport.MaximumBatchAccounts - 1;
            for (ulong from = first; from <= newest && waiting.Count <= DailyCadence.MaximumSteps; from += (ulong)perBatch)
            {
                var days = Enumerable.Range(0, perBatch).Select(offset => from + (ulong)offset)
                    .Where(candidate => candidate <= newest).Select(candidate => (uint)candidate).ToArray();
                var read = await rpc.ReadAccounts(rpc.Base, new[] { ClockSysvar }.Concat(days.Select(addresses.Daily)).ToArray(),
                    minContextSlot: minContextSlot, cancellation: token).ConfigureAwait(false);
                result.Slot = Math.Max(result.Slot, read.Slot);
                long? chainNow = ChainTime(read.Accounts[0].Envelope);
                for (int index = 0; index < days.Length; index++)
                    if (read.Accounts[index + 1].Envelope != null)
                        waiting.Add((accounts.ArenaDaily(read.Accounts[index + 1].Envelope, days[index]), chainNow));
            }
            var steps = new List<CadenceStep>();
            for (int index = 0; index < waiting.Count && steps.Count < DailyCadence.MaximumSteps; index++)
            {
                var (daily, chainNow) = waiting[index];
                uint? following = index + 1 < waiting.Count ? (uint)waiting[index + 1].Daily["day_id"]
                    : (uint)daily["day_id"] == newest ? result.PrepareDay : null;
                if (DailyCadence.Finalized(daily) || !following.HasValue || !chainNow.HasValue ||
                    !DailyCadence.WindowDone(daily, chainNow.Value)) break;
                steps.Add(new CadenceStep((uint)daily["day_id"], following.Value, DailyCadence.RetainedRows(daily)));
            }
            result.Steps = steps.AsReadOnly();
            return result;
        }

        public const string ClockSysvar = "SysvarC1ock11111111111111111111111111111111";
        private const string SysvarOwner = "Sysvar1111111111111111111111111111111111111";

        private static long? ChainTime(AccountEnvelope clock) =>
            clock == null || clock.Owner != SysvarOwner || clock.Data.Length < 40 ? (long?)null : BitConverter.ToInt64(clock.Data, 32);
    }
}
