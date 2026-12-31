namespace ZKube.Core.Generated
{
    public static class Protocol
    {
        public const ulong EntryLamports = 10000000UL;
        public const ulong ClaimWindowSeconds = 2592000UL;
        public const ulong RunRecoverySeconds = 21600UL;
        public const ulong FinalizationBaseUnits = 80000UL;
        public const ulong FinalizationRowUnits = 240UL;
        public const ulong FinalizationFollowingReserveUnits = 400000UL;
        public const ulong TransactionComputeUnits = 1400000UL;
        public const ulong FirstEntryPeakRentLamports = 7426640UL;
        public const ulong ArenaPlayerRentLamports = 1798320UL;
        public const ulong DelegationChargeLamports = 3000000UL;
        public const ulong DeviceDepositRuns = 4UL;
        public const ulong PayoutUnitLamports = 1000000UL;
        public const ulong SystemAccountRentLamports = 650240UL;
        public const uint ArenaBoardCapacity = 1536U;
        public const uint DailyMaxMoves = 100U;
        public const uint ProtocolAccountVersion = 8U;
        public const uint PlayerStateAccountVersion = 4U;
        public const uint CatalogVersion = 4U;
        public const uint MaxEmblemId = 12U;
        public const uint MaxFrameTier = 4U;
        public static readonly ushort[] CampaignTargets = { 10, 14, 18, 22, 27, 32, 37, 42, 46, 50 };
        public static readonly byte[][] DailyThemes =
        {
            new byte[] { 0, 0 },
            new byte[] { 1, 2 },
            new byte[] { 1, 3 },
            new byte[] { 4, 2 },
            new byte[] { 4, 3 },
            new byte[] { 2, 1 },
            new byte[] { 2, 2 },
            new byte[] { 2, 3 },
            new byte[] { 2, 4 },
            new byte[] { 6, 0 },
            new byte[] { 7, 0 },
            new byte[] { 8, 0 },
            new byte[] { 17, 7 },
            new byte[] { 17, 8 },
            new byte[] { 18, 3 },
            new byte[] { 18, 4 },
        };
        public const uint PressureStep = 15;
        public const byte ChargeCap = 3;
        public static uint PressureMultiplierPercent(byte tier) => 100U + 50U * tier;
        public static readonly RealmDefinition[] Realms =
        {
            new RealmDefinition(1, new ushort[] { 3, 1, 2, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(0, new byte[] { 18, 4, 3 }, new byte[] { 11, 1, 2 }),
                new LevelDefinition(0, new byte[] { 1, 2, 2 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(0, new byte[] { 6, 0, 3 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(0, new byte[] { 18, 3, 10 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(1, new byte[] { 7, 0, 2 }, new byte[] { 11, 1, 4 }),
                new LevelDefinition(1, new byte[] { 1, 2, 5 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(1, new byte[] { 18, 2, 6 }, new byte[] { 12, 0, 9 }),
                new LevelDefinition(2, new byte[] { 6, 0, 7 }, new byte[] { 11, 1, 5 }),
                new LevelDefinition(2, new byte[] { 1, 2, 8 }, new byte[] { 12, 0, 10 }),
                new LevelDefinition(3, new byte[] { 8, 0, 20 }, new byte[] { 16, 0, 1 }),
            }),
            new RealmDefinition(2, new ushort[] { 1, 2, 6, 6 }, new LevelDefinition[]
            {
                new LevelDefinition(1, new byte[] { 17, 5, 2 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(1, new byte[] { 8, 0, 3 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(1, new byte[] { 17, 6, 2 }, new byte[] { 12, 3, 2 }),
                new LevelDefinition(2, new byte[] { 6, 0, 3 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(2, new byte[] { 17, 7, 2 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(2, new byte[] { 7, 0, 4 }, new byte[] { 12, 0, 9 }),
                new LevelDefinition(3, new byte[] { 17, 7, 5 }, new byte[] { 12, 0, 10 }),
                new LevelDefinition(3, new byte[] { 6, 0, 6 }, new byte[] { 11, 1, 4 }),
                new LevelDefinition(4, new byte[] { 17, 8, 5 }, new byte[] { 16, 0, 1 }),
                new LevelDefinition(4, new byte[] { 8, 0, 8 }, new byte[] { 11, 1, 5 }),
            }),
            new RealmDefinition(3, new ushort[] { 2, 8, 10, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(1, new byte[] { 2, 2, 12 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(1, new byte[] { 8, 0, 4 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(2, new byte[] { 2, 1, 33 }, new byte[] { 12, 0, 8 }),
                new LevelDefinition(2, new byte[] { 6, 0, 2 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(2, new byte[] { 8, 0, 8 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(3, new byte[] { 2, 2, 31 }, new byte[] { 12, 2, 4 }),
                new LevelDefinition(3, new byte[] { 6, 0, 2 }, new byte[] { 12, 1, 6 }),
                new LevelDefinition(4, new byte[] { 2, 1, 48 }, new byte[] { 16, 0, 1 }),
                new LevelDefinition(4, new byte[] { 8, 0, 10 }, new byte[] { 12, 0, 12 }),
                new LevelDefinition(5, new byte[] { 6, 0, 2 }, new byte[] { 12, 3, 3 }),
            }),
            new RealmDefinition(4, new ushort[] { 1, 9, 3, 6 }, new LevelDefinition[]
            {
                new LevelDefinition(2, new byte[] { 18, 4, 2 }, new byte[] { 12, 0, 7 }),
                new LevelDefinition(2, new byte[] { 6, 0, 2 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(2, new byte[] { 18, 3, 2 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(3, new byte[] { 6, 0, 3 }, new byte[] { 12, 0, 8 }),
                new LevelDefinition(3, new byte[] { 18, 4, 6 }, new byte[] { 12, 3, 2 }),
                new LevelDefinition(3, new byte[] { 7, 0, 2 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(4, new byte[] { 18, 3, 3 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(4, new byte[] { 6, 0, 4 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(5, new byte[] { 18, 2, 2 }, new byte[] { 16, 0, 1 }),
                new LevelDefinition(5, new byte[] { 6, 0, 3 }, new byte[] { 11, 1, 6 }),
            }),
            new RealmDefinition(5, new ushort[] { 3, 7, 2, 5 }, new LevelDefinition[]
            {
                new LevelDefinition(2, new byte[] { 1, 2, 2 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(2, new byte[] { 5, 3, 2 }, new byte[] { 12, 2, 4 }),
                new LevelDefinition(3, new byte[] { 1, 2, 3 }, new byte[] { 12, 0, 8 }),
                new LevelDefinition(3, new byte[] { 6, 0, 2 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(3, new byte[] { 5, 3, 4 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(5, new byte[] { 1, 2, 4 }, new byte[] { 14, 6, 1 }),
                new LevelDefinition(5, new byte[] { 8, 0, 6 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(5, new byte[] { 6, 0, 2 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(5, new byte[] { 1, 3, 2 }, new byte[] { 16, 0, 1 }),
                new LevelDefinition(6, new byte[] { 1, 2, 3 }, new byte[] { 15, 1, 1 }),
            }),
            new RealmDefinition(6, new ushort[] { 2, 6, 0, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(3, new byte[] { 2, 1, 13 }, new byte[] { 12, 2, 3 }),
                new LevelDefinition(3, new byte[] { 2, 2, 12 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(3, new byte[] { 6, 0, 2 }, new byte[] { 12, 1, 4 }),
                new LevelDefinition(4, new byte[] { 2, 3, 12 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(4, new byte[] { 8, 0, 8 }, new byte[] { 12, 3, 3 }),
                new LevelDefinition(4, new byte[] { 2, 4, 11 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(5, new byte[] { 6, 0, 3 }, new byte[] { 12, 4, 2 }),
                new LevelDefinition(5, new byte[] { 2, 2, 24 }, new byte[] { 12, 0, 10 }),
                new LevelDefinition(6, new byte[] { 8, 0, 12 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(6, new byte[] { 6, 0, 3 }, new byte[] { 15, 1, 1 }),
            }),
            new RealmDefinition(7, new ushort[] { 1, 8, 8, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(3, new byte[] { 18, 3, 2 }, new byte[] { 10, 2, 1 }),
                new LevelDefinition(3, new byte[] { 4, 2, 2 }, new byte[] { 12, 3, 2 }),
                new LevelDefinition(4, new byte[] { 18, 2, 2 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(4, new byte[] { 6, 0, 2 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(4, new byte[] { 4, 2, 3 }, new byte[] { 16, 0, 1 }),
                new LevelDefinition(5, new byte[] { 18, 3, 3 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(5, new byte[] { 8, 0, 4 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(6, new byte[] { 4, 2, 4 }, new byte[] { 12, 4, 2 }),
                new LevelDefinition(6, new byte[] { 18, 2, 2 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(7, new byte[] { 6, 0, 2 }, new byte[] { 16, 0, 1 }),
            }),
            new RealmDefinition(8, new ushort[] { 3, 9, 4, 6 }, new LevelDefinition[]
            {
                new LevelDefinition(4, new byte[] { 17, 6, 2 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(4, new byte[] { 1, 2, 2 }, new byte[] { 12, 0, 7 }),
                new LevelDefinition(4, new byte[] { 17, 6, 4 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(5, new byte[] { 8, 0, 6 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(5, new byte[] { 17, 7, 4 }, new byte[] { 12, 0, 9 }),
                new LevelDefinition(5, new byte[] { 6, 0, 2 }, new byte[] { 9, 2, 1 }),
                new LevelDefinition(6, new byte[] { 6, 0, 2 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(6, new byte[] { 17, 7, 5 }, new byte[] { 12, 3, 3 }),
                new LevelDefinition(6, new byte[] { 8, 0, 8 }, new byte[] { 14, 6, 1 }),
                new LevelDefinition(7, new byte[] { 6, 0, 2 }, new byte[] { 16, 0, 1 }),
            }),
            new RealmDefinition(9, new ushort[] { 2, 2, 8, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(4, new byte[] { 1, 2, 2 }, new byte[] { 12, 0, 7 }),
                new LevelDefinition(4, new byte[] { 1, 2, 3 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(5, new byte[] { 8, 0, 5 }, new byte[] { 11, 1, 4 }),
                new LevelDefinition(5, new byte[] { 1, 2, 4 }, new byte[] { 11, 1, 3 }),
                new LevelDefinition(5, new byte[] { 6, 0, 2 }, new byte[] { 12, 3, 3 }),
                new LevelDefinition(6, new byte[] { 1, 2, 3 }, new byte[] { 12, 3, 3 }),
                new LevelDefinition(6, new byte[] { 8, 0, 8 }, new byte[] { 9, 3, 1 }),
                new LevelDefinition(7, new byte[] { 1, 2, 4 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(7, new byte[] { 6, 0, 3 }, new byte[] { 11, 1, 5 }),
                new LevelDefinition(7, new byte[] { 1, 2, 5 }, new byte[] { 16, 0, 1 }),
            }),
            new RealmDefinition(10, new ushort[] { 1, 7, 3, 4 }, new LevelDefinition[]
            {
                new LevelDefinition(5, new byte[] { 2, 4, 3 }, new byte[] { 10, 2, 1 }),
                new LevelDefinition(5, new byte[] { 17, 6, 2 }, new byte[] { 12, 4, 2 }),
                new LevelDefinition(6, new byte[] { 17, 7, 2 }, new byte[] { 11, 1, 4 }),
                new LevelDefinition(6, new byte[] { 2, 4, 7 }, new byte[] { 12, 0, 7 }),
                new LevelDefinition(6, new byte[] { 17, 7, 3 }, new byte[] { 13, 0, 1 }),
                new LevelDefinition(7, new byte[] { 4, 2, 2 }, new byte[] { 11, 2, 2 }),
                new LevelDefinition(7, new byte[] { 17, 8, 2 }, new byte[] { 10, 2, 1 }),
                new LevelDefinition(7, new byte[] { 2, 4, 9 }, new byte[] { 11, 1, 5 }),
                new LevelDefinition(7, new byte[] { 6, 0, 2 }, new byte[] { 15, 1, 1 }),
                new LevelDefinition(7, new byte[] { 17, 8, 3 }, new byte[] { 16, 0, 1 }),
            }),
        };
    }
    public sealed class RealmDefinition
    {
        public readonly byte MapId;
        public readonly ushort[] GuardianAndHeight;
        public readonly LevelDefinition[] Levels;
        public RealmDefinition(byte id, ushort[] rules, LevelDefinition[] levels) { MapId = id; GuardianAndHeight = rules; Levels = levels; }
    }
    public sealed class LevelDefinition
    {
        public readonly byte Tier;
        public readonly byte[] Primary;
        public readonly byte[] Secondary;
        public LevelDefinition(byte tier, byte[] primary, byte[] secondary) { Tier = tier; Primary = primary; Secondary = secondary; }
    }
}
