using ZKube.Core.Generated;
using System.Globalization;
using ZKube.Core;
using ZKube.Presentation;

namespace ZKube.Integration.Presentation
{
    public static class MoneyText
    {
        public static string Board(string kind, PageCatalog catalog, uint? day = null)
        {
            if (kind == "score") return Words.ArenaBoardScore;
            if (!day.HasValue) return Words.ArenaBoardObjective;
            var daily = NativeEngine.Daily(day.Value);
            if (daily.Kind == 0) return Words.ArenaBoardObjective;
            string name = catalog.ObjectiveName(daily.Kind, daily.Value);
            return string.IsNullOrEmpty(name) ? Words.ArenaBoardObjective : name;
        }

        public static string Sol(ulong lamports) => Figure(lamports) + CurrencyMark.Tag;
        public static string SolInWords(ulong lamports) => Words.FormatSol(Figure(lamports));
        private static string Figure(ulong lamports) => Words.Decimal(lamports / 1000000000m, "0.00#######");
    }
}
