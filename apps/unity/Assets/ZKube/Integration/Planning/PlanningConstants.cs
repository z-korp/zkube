namespace ZKube.Integration.Planning
{
    public static class PlanningConstants
    {
        public const uint ComputeUnitLimit = 400000U;
        public const uint ComputeUnitPrice = 1000U;
        public const uint LargestKreditPack = 25U;
        public const uint SettlementReserveLamports = 5000U;
        public const uint SessionLifetimeSeconds = 604500U;
        public const uint ClaimLookbackDays = (uint)(ZKube.Core.Generated.Protocol.ClaimWindowSeconds / 86400UL) + 1U;
        public const int MaxAutoClaims = 2;
        public const string SystemProgram = "11111111111111111111111111111111";
        public const string ComputeBudgetProgram = "ComputeBudget111111111111111111111111111111";
        public const string DelegationProgram = "DELeGGvXpWV2fqJUhqcF5ZSYMS4JTLjteaAMARRSaeSh";
        public const string MagicContext = "MagicContext1111111111111111111111111111111";
        public static readonly byte[] RevokeSessionDiscriminator = { 211, 59, 125, 188, 43, 155, 8, 102 };
    }
}
