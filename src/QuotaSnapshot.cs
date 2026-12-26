using System;
using System.Collections.Generic;
using System.Globalization;

namespace QuotaPulse
{
    public sealed class QuotaWindow
    {
        public int Minutes { get; set; }
        public decimal RemainingPercent { get; set; }
        public long? ResetEpoch { get; set; }
        public string Label
        {
            get
            {
                if (Minutes == 10080) return "Weekly";
                if (Minutes == 300) return "5-hour";
                if (Minutes % 1440 == 0) return (Minutes / 1440) + "-day";
                if (Minutes % 60 == 0) return (Minutes / 60) + "-hour";
                return Minutes + "-minute";
            }
        }
        public string PercentText { get { return RemainingPercent.ToString("0.#", CultureInfo.CurrentCulture) + "%"; } }
        public string ResetText
        {
            get
            {
                if (!ResetEpoch.HasValue) return "Reset time unavailable";
                return "Resets " + QuotaSnapshot.Epoch.AddSeconds(ResetEpoch.Value).ToLocalTime().ToString("MMM d, h:mm tt");
            }
        }
    }

    public sealed class QuotaSnapshot
    {
        internal static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public List<QuotaWindow> Windows { get; set; }
        public string Plan { get; set; }
        public string Credits { get; set; }
        public int? BankedResets { get; set; }
        public long ObservedEpoch { get; set; }
        internal DateTimeOffset ObservedAt { get { return Epoch.AddSeconds(ObservedEpoch); } }

        internal static QuotaSnapshot Parse(IDictionary<string, object> result, string plan)
        {
            var buckets = CodexConnection.Object(CodexConnection.Get(result, "rateLimitsByLimitId"));
            var bucket = CodexConnection.Object(CodexConnection.Get(buckets, "codex"));
            if (bucket == null)
            {
                bucket = CodexConnection.Object(CodexConnection.Get(result, "rateLimits"));
                string key = CodexConnection.Text(bucket, "limitId");
                if (key != null && key != "codex") bucket = null;
            }
            var snapshot = new QuotaSnapshot
            {
                Windows = new List<QuotaWindow>(), Plan = PlanLabel(CodexConnection.Text(bucket, "planType") ?? plan),
                ObservedEpoch = (long)(DateTimeOffset.UtcNow - Epoch).TotalSeconds
            };
            foreach (string name in new[] { "primary", "secondary" })
            {
                var window = CodexConnection.Object(CodexConnection.Get(bucket, name));
                int minutes;
                decimal used;
                if (!int.TryParse(Numeric(window, "windowDurationMins"), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) ||
                    minutes <= 0 || !decimal.TryParse(Numeric(window, "usedPercent"), NumberStyles.Number, CultureInfo.InvariantCulture, out used) ||
                    used < 0 || used > 100) continue;
                var parsed = new QuotaWindow { Minutes = minutes, RemainingPercent = 100 - used };
                long reset;
                if (long.TryParse(Numeric(window, "resetsAt"), NumberStyles.None, CultureInfo.InvariantCulture, out reset) &&
                    reset > 0 && reset <= 253402300799L) parsed.ResetEpoch = reset;
                if (!snapshot.Windows.Exists(item => item.Minutes == minutes)) snapshot.Windows.Add(parsed);
            }
            snapshot.Windows.Sort((a, b) => b.Minutes.CompareTo(a.Minutes));
            var credits = CodexConnection.Object(CodexConnection.Get(bucket, "credits"));
            decimal balance;
            if (object.Equals(CodexConnection.Get(credits, "unlimited"), true)) snapshot.Credits = "Unlimited";
            else if (decimal.TryParse(Numeric(credits, "balance"), NumberStyles.Number, CultureInfo.InvariantCulture, out balance) && balance >= 0)
                snapshot.Credits = balance.ToString("#,0.##", CultureInfo.CurrentCulture);
            var resets = CodexConnection.Object(CodexConnection.Get(result, "rateLimitResetCredits"));
            int count;
            if (int.TryParse(Numeric(resets, "availableCount"), NumberStyles.None, CultureInfo.InvariantCulture, out count)) snapshot.BankedResets = count;
            return snapshot;
        }

        private static string Numeric(IDictionary<string, object> data, string key)
        {
            object value = CodexConnection.Get(data, key);
            if (value is string || value is int || value is long || value is decimal || value is double)
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            return null;
        }

        private static string PlanLabel(string plan)
        {
            if (string.IsNullOrWhiteSpace(plan) || plan.Length > 32) return null;
            foreach (char c in plan) if (!char.IsLetterOrDigit(c) && c != '_' && c != '-') return null;
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(plan.Replace('_', ' '));
        }
    }
}
