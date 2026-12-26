using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

using System.Text.RegularExpressions;

namespace QuotaPulse
{
    internal sealed class QuotaReading
    {
        public int? FiveHourPercent { get; set; }
        internal long? FiveHourResetEpoch { get; private set; }
        public string FiveHourReset { get; set; }
        public int RemainingPercent { get; private set; }
        public string ResetDisplay { get; private set; }
        public string CreditsDisplay { get; set; }
        public string AvailableResets { get; set; }
        public DateTimeOffset? ResetAt { get; private set; }
        public DateTimeOffset ObservedAt { get; private set; }
        public string Source { get; private set; }
        public bool IsWaiting { get; private set; }
        public bool IsStale { get; private set; }
        private bool unavailable;
        internal static int RefreshIntervalMinutes = 30;

        public string DisplayText
        {
            get { return IsWaiting ? "--%" : RemainingPercent.ToString() + "%"; }
        }

        public string UpdatedLabel
        {
            get
            {
                TimeSpan age = DateTimeOffset.Now - ObservedAt;
                if (age.TotalMinutes < -5) return "clock changed";
                if (age.TotalMinutes < 1)
                {
                    return "just now";
                }
                if (age.TotalHours < 1)
                {
                    return ((int)Math.Floor(age.TotalMinutes)).ToString() + "m ago";
                }
                return ObservedAt.LocalDateTime.ToString("MMM d, h:mm tt");
            }
        }

        public string Plan { get; private set; }

        internal static QuotaReading FromSnapshot(QuotaSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Windows == null || snapshot.Windows.Count > 2 ||
                snapshot.ObservedEpoch <= 0 || snapshot.ObservedEpoch > 253402300799L ||
                snapshot.ObservedAt > DateTimeOffset.UtcNow.AddMinutes(5)) return null;
            QuotaWindow week = null, shortLimit = null;
            foreach (var window in snapshot.Windows)
            {
                if (window == null || window.Minutes <= 0 || window.RemainingPercent < 0 || window.RemainingPercent > 100 ||
                    (window.ResetEpoch.HasValue && (window.ResetEpoch.Value <= 0 || window.ResetEpoch.Value > 253402300799L))) return null;
                if (window.Minutes == 10080) week = window;
                if (window.Minutes == 300) shortLimit = window;
            }
            // History and reset detection are weekly. Never substitute another bucket for the week.
            if (week == null) return null;
            var reset = week.ResetEpoch.HasValue ? (DateTimeOffset?)QuotaSnapshot.Epoch.AddSeconds(week.ResetEpoch.Value).ToLocalTime() : null;
            var reading = new QuotaReading
            {
                ObservedAt = snapshot.ObservedAt.ToLocalTime(),
                Source = "CodexAppServer",
                Plan = snapshot.Plan,
                RemainingPercent = Percent(week),
                ResetAt = reset,
                ResetDisplay = reset.HasValue ? reset.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.GetCultureInfo("en-US")) : "Not reported",
                CreditsDisplay = string.IsNullOrEmpty(snapshot.Credits) ? "Not reported" : snapshot.Credits,
                AvailableResets = snapshot.BankedResets.HasValue && snapshot.BankedResets.Value >= 0 ? snapshot.BankedResets.Value.ToString() : "Not reported"
            };
            if (shortLimit != null)
            {
                reading.FiveHourPercent = Percent(shortLimit);
                reading.FiveHourResetEpoch = shortLimit.ResetEpoch;
                reading.FiveHourReset = shortLimit.ResetEpoch.HasValue ?
                    QuotaSnapshot.Epoch.AddSeconds(shortLimit.ResetEpoch.Value).ToLocalTime().ToString("MMM d, h:mm tt") : "Not reported";
            }
            reading.RefreshFreshness();
            return reading;
        }

        private static int Percent(QuotaWindow window)
        {
            // A fractional remaining amount must not manufacture a return to 100%.
            return (int)Math.Floor(window.RemainingPercent);
        }

        public static QuotaReading CreateWaiting()
        {
            return new QuotaReading
            {
                RemainingPercent = -1,
                ResetDisplay = "waiting for first live reading",
                ResetAt = null,
                ObservedAt = DateTimeOffset.Now,
                Source = "Waiting",
                CreditsDisplay = "Not reported", AvailableResets = "Not reported",
                IsWaiting = true,
                IsStale = false
            };
        }

        public static QuotaReading Parse(string json)
        {
            var serializer = new JavaScriptSerializer();
            object root = serializer.DeserializeObject(json);
            var data = root as IDictionary<string, object>;
            if (data == null)
            {
                throw new InvalidDataException("Root must be an object.");
            }

            int version = ReadInteger(data, "version");
            if (version != 1)
            {
                throw new InvalidDataException("Unsupported schema version.");
            }

            int percent = ReadInteger(data, "remainingPercent");
            if (percent < 0 || percent > 100)
            {
                throw new InvalidDataException("Percentage must be from 0 to 100.");
            }

            string reset = ReadString(data, "resetDisplay");
            if (reset.Length < 3 || reset.Length > 80)
            {
                throw new InvalidDataException("Reset label is invalid.");
            }

            DateTimeOffset parsedReset;
            DateTimeOffset? resetAt = DateTimeOffset.TryParse(
                reset,
                CultureInfo.GetCultureInfo("en-US"),
                DateTimeStyles.AllowWhiteSpaces,
                out parsedReset)
                ? (DateTimeOffset?)parsedReset
                : null;

            DateTimeOffset observed;
            if (!DateTimeOffset.TryParse(ReadString(data, "observedAt"), out observed))
            {
                throw new InvalidDataException("Observation timestamp is invalid.");
            }
            if (observed > DateTimeOffset.Now.AddMinutes(5))
            {
                throw new InvalidDataException("Observation timestamp is in the future.");
            }
            resetAt = QuotaResetTime.Parse(reset, observed);

            string source = ReadString(data, "source");
            var result = new QuotaReading
            {
                RemainingPercent = percent,
                ResetDisplay = reset,
                ResetAt = resetAt,
                ObservedAt = observed,
                Source = source,
                IsWaiting = false
            };
            object optional;
            result.CreditsDisplay = QuotaProviderPolicy.Credits(data.TryGetValue("creditsDisplay", out optional) ? optional : null);
            result.AvailableResets = QuotaProviderPolicy.Resets(data.TryGetValue("availableResets", out optional) ? optional : null);
            int shortPercent;
            if (data.TryGetValue("fiveHourPercent", out optional) && optional != null && int.TryParse(Convert.ToString(optional), out shortPercent) && shortPercent >= 0 && shortPercent <= 100)
            {
                result.FiveHourPercent = shortPercent;
                result.FiveHourReset = data.TryGetValue("fiveHourReset", out optional) && optional != null ? Convert.ToString(optional) : "Not reported";
            }
            result.RefreshFreshness();
            return result;
        }

        public void RefreshFreshness()
        {
            double ageMinutes = (DateTimeOffset.Now - ObservedAt).TotalMinutes;
            IsStale = !IsWaiting && (unavailable || ageMinutes < -5 || ageMinutes > RefreshIntervalMinutes * 2 + 5);
        }

        public void MarkUnavailable()
        {
            unavailable = true;
            RefreshFreshness();
        }

        internal static bool DetectReset(QuotaReading previous, QuotaReading next)
        {
            if (previous == null || next == null || previous.IsWaiting || next.IsWaiting ||
                next.ObservedAt <= previous.ObservedAt) return false;
            // Ignore minute-scale display corrections; a new weekly window is a material advance.
            if (previous.ResetAt.HasValue && next.ResetAt.HasValue &&
                next.ResetAt.Value - previous.ResetAt.Value > TimeSpan.FromHours(1)) return true;
            return previous.RemainingPercent < 100 && next.RemainingPercent == 100;
        }

        private static int ReadInteger(IDictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null)
            {
                throw new InvalidDataException("Missing " + key + ".");
            }
            int result;
            if (!int.TryParse(Convert.ToString(value), out result))
            {
                throw new InvalidDataException(key + " must be an integer.");
            }
            return result;
        }

        private static string ReadString(IDictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null)
            {
                throw new InvalidDataException("Missing " + key + ".");
            }
            string result = Convert.ToString(value).Trim();
            if (result.Length == 0)
            {
                throw new InvalidDataException(key + " cannot be empty.");
            }
            return result;
        }
    }

    internal static class QuotaProviderPolicy
    {
        internal static bool CanReplaceReading(QuotaReading previous, QuotaReading next, DateTimeOffset now)
        {
            if (next == null || next.IsWaiting || next.ObservedAt > now.AddMinutes(5)) return false;
            return previous == null || previous.IsWaiting || next.ObservedAt > previous.ObservedAt ||
                previous.ObservedAt > now.AddMinutes(5);
        }

        internal static string Credits(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
            return Regex.IsMatch(text, @"\A(?:0|[1-9]\d{0,17}|[1-9]\d{0,2}(?:,\d{3}){1,5})(?:\.\d{1,6})?\z")
                ? text : "Not reported";
        }

        internal static string Resets(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
            return Regex.IsMatch(text, @"\A(?:0|[1-9]\d{0,3})\z") ? text : "Not reported";
        }
    }

}
