using System;
using System.Globalization;
using System.Text;

namespace ZKube.Core.Generated
{
    public static partial class Words
    {
        public static int Language { get; private set; }
        public static string Code => Codes[Language];
        public static event Action Changed;

        public static int Find(string code)
        {
            if (string.IsNullOrEmpty(code)) return 0;
            int exact = Array.IndexOf(Codes, code);
            if (exact >= 0) return exact;
            string family = code.Split('-')[0];
            for (int i = 0; i < Codes.Length; i++) if (Codes[i].Split('-')[0] == family) return i;
            return 0;
        }
        public static void Use(string code)
        {
            int next = Find(code);
            if (next == Language) return;
            Language = next; Changed?.Invoke();
        }

        public static string ScriptCharacters(int language)
        {
            var own = new StringBuilder();
            if (ScriptFonts[language] != null) foreach (char c in CharactersOf[language]) if (c > '\u2e7f') own.Append(c);
            return own.ToString();
        }

        public static string At(int row) => tables[Language][row];
        private static string Counted(int row, long n) => tables[Language][row + Form(n)];
        private static int Form(long n)
        {
            switch (plurals[Language])
            {
                case 0: return n == 1 ? 0 : 1;
                case 1: return n == 0 || n == 1 ? 0 : 1;
                case 3: return n % 10 == 1 && n % 100 != 11 ? 0 : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14) ? 1 : 2;
                default: return 0;
            }
        }

        public static string Number(ulong value)
        {
            string digits = value.ToString(CultureInfo.InvariantCulture);
            if (digits.Length <= 3) return digits;
            var grouped = new StringBuilder(digits.Length + digits.Length / 3);
            for (int i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0) grouped.Append(FormatThousands);
                grouped.Append(digits[i]);
            }
            return grouped.ToString();
        }
        public static string Number(long value) => value < 0 ? "-" + Number((ulong)(-value)) : Number((ulong)value);
        public static string Decimal(decimal value, string format) =>
            value.ToString(format, CultureInfo.InvariantCulture).Replace(".", FormatDecimal);

        public static string Month(int month) => At(monthRow + month - 1);
        public static string Weekday(DayOfWeek day) => At(weekdayRow + (int)day);
        public static string Date(DateTime day) => FormatDate(DayOfMonth(day), Month(day.Month));
        public static string DateWithWeekday(DateTime day) => FormatDateWeekday(Weekday(day.DayOfWeek), DayOfMonth(day), Month(day.Month));
        public static string DateWithYear(DateTime day) =>
            FormatDateYear(DayOfMonth(day), Month(day.Month), day.Year.ToString(CultureInfo.InvariantCulture));
        private static string DayOfMonth(DateTime day) => day.Day == 1 ? FormatDayFirst : day.Day.ToString(CultureInfo.InvariantCulture);

        public static string Compact(decimal value)
        {
            int step = int.Parse(FormatCompactStep, CultureInfo.InvariantCulture);
            decimal unit = 1; for (int i = 0; i < step; i++) unit *= 10;
            if (value < unit) return Decimal(value, "0.#");
            int size = 0;
            while (value >= unit && size < CompactUnits) { value /= unit; size++; }
            return Decimal(decimal.Truncate(value * 10) / 10, "0.0") + At(compactRow + size - 1);
        }
    }
}
