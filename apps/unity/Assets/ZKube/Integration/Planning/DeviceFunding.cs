using ZKube.Core.Generated;

namespace ZKube.Integration.Planning
{
    public static class DeviceFunding
    {
        public const ulong TransactionFeeLamports =
            5000UL + (ulong)PlanningConstants.ComputeUnitLimit * PlanningConstants.ComputeUnitPrice / 1000000UL;
        public const ulong DelegationChargeLamports = Protocol.DelegationChargeLamports;
        public const ulong RunCostLamports = 2UL * TransactionFeeLamports + DelegationChargeLamports;

        public static ulong EntryBalanceLamports(bool dailyPlayerExists) =>
            Protocol.SystemAccountRentLamports + Protocol.FirstEntryPeakRentLamports -
            (dailyPlayerExists ? Protocol.ArenaPlayerRentLamports : 0UL) + TransactionFeeLamports;

        public const ulong RunCostShownLamports = (RunCostLamports + 50000UL) / 100000UL * 100000UL;

        public static readonly ulong DepositLamports = Protocol.PayoutUnitLamports * (
            (EntryBalanceLamports(false) + Protocol.DeviceDepositRuns * RunCostLamports +
             Protocol.PayoutUnitLamports - 1UL) / Protocol.PayoutUnitLamports);
    }
}
