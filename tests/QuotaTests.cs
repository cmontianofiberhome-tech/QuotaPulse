using System;


using System.Web.Script.Serialization;

namespace QuotaPulse
{
    internal static class QuotaTests
    {
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static QuotaSnapshot Parse(string json)
        {
            return QuotaSnapshot.Parse(CodexConnection.Object(new JavaScriptSerializer().DeserializeObject(json)), "plus");
        }

        private static void Main()
        {
            var both = Parse(@"{""rateLimitsByLimitId"":{""codex"":{""primary"":{""usedPercent"":20.5,""windowDurationMins"":300,""resetsAt"":1796659200},""secondary"":{""usedPercent"":10,""windowDurationMins"":10080},""credits"":{""balance"":""123.50""}}},""rateLimitResetCredits"":{""availableCount"":0}}");
            Require(both.Windows.Count == 2 && both.Windows[0].Label == "Weekly" && both.Windows[1].Label == "5-hour", "Recognize windows by duration");
            Require(both.Windows[0].RemainingPercent == 90 && both.Windows[1].RemainingPercent == 79.5m, "Convert used to remaining percentage");
            Require(both.Windows[1].ResetEpoch == 1796659200 && !both.Windows[0].ResetEpoch.HasValue, "Retain only reported reset times");
            Require(both.BankedResets == 0 && both.Credits != null && both.Plan == "Plus", "Read balances and preserve real zero");
            var weekly = Parse(@"{""rateLimits"":{""limitId"":""codex"",""primary"":{""usedPercent"":100,""windowDurationMins"":10080},""secondary"":null,""planType"":""pro""}}");
            Require(weekly.Windows.Count == 1 && weekly.Windows[0].Label == "Weekly" && weekly.Windows[0].RemainingPercent == 0, "Weekly-only and exhausted quota");
            Require(weekly.Credits == null && weekly.BankedResets == null && weekly.Plan == "Pro", "Missing balances stay unavailable");
            var malformed = Parse(@"{""rateLimits"":{""primary"":{""usedPercent"":-1,""windowDurationMins"":300},""secondary"":{""usedPercent"":101,""windowDurationMins"":10080}}}");
            Require(malformed.Windows.Count == 0, "Invalid percentages rejected");
            var foreign = Parse(@"{""rateLimits"":{""limitId"":""codex_other"",""primary"":{""usedPercent"":10,""windowDurationMins"":10080}}}");
            Require(foreign.Windows.Count == 0, "Exclude unrelated metered buckets");
            Console.WriteLine("PASS: 8 usage response assertions.");
        }
    }
}
