using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace QuotaPulse
{
    internal static class QuotaJson
    {
        internal static JavaScriptSerializer Serializer()
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = QuotaUsageHistory.MaxBytes };
            serializer.RegisterConverters(new[] { new TimestampConverter() });
            return serializer;
        }
        internal static T Load<T>(string path, int maximumBytes)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > maximumBytes) throw new InvalidDataException("Saved state exceeds its size limit.");
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    var text = new StringBuilder();
                    var buffer = new char[Math.Min(4096, maximumBytes + 1)];
                    int count;
                    while ((count = reader.Read(buffer, 0, Math.Min(buffer.Length, maximumBytes + 1 - text.Length))) > 0)
                    {
                        text.Append(buffer, 0, count);
                        if (text.Length > maximumBytes) throw new InvalidDataException("Saved state exceeds its size limit.");
                    }
                    return Serializer().Deserialize<T>(text.ToString());
                }
            }
        }
        private sealed class TimestampConverter : JavaScriptConverter
        {
            public override IEnumerable<Type> SupportedTypes { get { return new[] { typeof(DateTimeOffset), typeof(DateTimeOffset?) }; } }
            public override IDictionary<string, object> Serialize(object value, JavaScriptSerializer serializer)
            { return new Dictionary<string, object> { { "iso", ((DateTimeOffset)value).ToString("o", CultureInfo.InvariantCulture) } }; }
            public override object Deserialize(IDictionary<string, object> value, Type type, JavaScriptSerializer serializer)
            { return DateTimeOffset.Parse(Convert.ToString(value["iso"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind); }
        }
        internal static void Save(string path, object data)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, Serializer().Serialize(data));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    public sealed class QuotaPreferences
    {
        public int Version { get; set; }
        public int RefreshMinutes { get; set; }
        public bool ResetNotifications { get; set; }
        public bool NotificationSound { get; set; }
        public int ChartHours { get; set; }
        public bool ShowWeekly { get; set; }
        public bool ShowFiveHour { get; set; }
        public QuotaPreferences() { Version = 1; RefreshMinutes = 30; ResetNotifications = true; ChartHours = 5; ShowWeekly = ShowFiveHour = true; }
        internal QuotaPreferences Copy() { return (QuotaPreferences)MemberwiseClone(); }
        public static QuotaPreferences Load(string path)
        {
            try
            {
                var result = QuotaJson.Load<QuotaPreferences>(path, 16384);
                if (result == null || result.Version != 1 || result.RefreshMinutes < 1 || result.RefreshMinutes > 1440)
                    return new QuotaPreferences();
                if (result.ChartHours != 5 && result.ChartHours != 24 && result.ChartHours != 168) result.ChartHours = 5;
                if (!result.ShowWeekly && !result.ShowFiveHour) result.ShowWeekly = result.ShowFiveHour = true;
                return result;
            }
            catch { return new QuotaPreferences(); }
        }
        public void Save(string path)
        {
            if (Version != 1 || RefreshMinutes < 1 || RefreshMinutes > 1440)
                throw new InvalidDataException("Refresh interval must be from 1 to 1440 minutes.");
            QuotaJson.Save(path, this);
        }
    }

    public sealed class QuotaRefreshSchedule
    {
        public int Version { get; set; }
        public DateTimeOffset? LastSuccess { get; set; }
        public DateTimeOffset NextRefresh { get; set; }
        public int Failures { get; set; }
        public QuotaRefreshSchedule() { Version = 1; NextRefresh = DateTimeOffset.UtcNow; }
        public static QuotaRefreshSchedule Load(string path)
        {
            try
            {
                var value = QuotaJson.Load<QuotaRefreshSchedule>(path, 16384);
                if (value != null && value.Version == 1 && value.Failures >= 0 && value.Failures <= 4 &&
                    value.NextRefresh <= DateTimeOffset.UtcNow.AddDays(1).AddMinutes(5) &&
                    (!value.LastSuccess.HasValue || value.LastSuccess <= DateTimeOffset.UtcNow.AddMinutes(5))) return value;
            }
            catch { }
            return new QuotaRefreshSchedule();
        }
        public bool IsDue(DateTimeOffset now)
        {
            // Recover after a backwards system-clock correction rather than waiting for the old clock to catch up.
            return now >= NextRefresh || (LastSuccess.HasValue && LastSuccess.Value - now > TimeSpan.FromMinutes(5));
        }
        public void Succeed(DateTimeOffset observed, int minutes)
        {
            LastSuccess = observed; Failures = 0; NextRefresh = observed.AddMinutes(minutes);
        }
        public void Reconfigure(int minutes, DateTimeOffset now)
        {
            Failures = 0;
            NextRefresh = LastSuccess.HasValue && LastSuccess.Value <= now.AddMinutes(5) ? LastSuccess.Value.AddMinutes(minutes) : now;
        }
        public void Fail(int minutes, DateTimeOffset now, bool authentication)
        {
            Failures = authentication ? 4 : Math.Min(4, Failures + 1);
            int delay = Failures == 1 ? 1 : Failures == 2 ? 2 : Failures == 3 ? 5 : minutes;
            NextRefresh = now.AddMinutes(Math.Min(minutes, delay));
        }
        public void Save(string path) { QuotaJson.Save(path, this); }
    }

    public sealed class QuotaResetEvent
    {
        public string Key { get; set; }
        public DateTimeOffset DetectedAt { get; set; }
        public int RemainingPercent { get; set; }
        public string ResetDisplay { get; set; }
        public bool NotificationEnabled { get; set; }
        public override string ToString()
        {
            return DetectedAt.LocalDateTime.ToString("MMM d, h:mm tt") + " | " + RemainingPercent +
                "% remaining | Resets " + ResetDisplay;
        }
    }

    public sealed class QuotaNotificationState
    {
        public int Version { get; set; }
        public string LastReadingJson { get; set; }
        public DateTimeOffset? LastKnownResetAt { get; set; }
        public List<QuotaResetEvent> Events { get; set; }
        public QuotaNotificationState() { Version = 1; Events = new List<QuotaResetEvent>(); }
        public static QuotaNotificationState Load(string path)
        {
            try
            {
                var value = QuotaJson.Load<QuotaNotificationState>(path, 262144);
                if (value != null && value.Version == 1 && value.Events != null)
                {
                    var valid = new List<QuotaResetEvent>();
                    foreach (var item in value.Events)
                        if (item != null && !string.IsNullOrEmpty(item.Key) && item.Key.Length <= 128 &&
                            item.RemainingPercent >= 0 && item.RemainingPercent <= 100 && item.DetectedAt != default(DateTimeOffset) &&
                            !string.IsNullOrEmpty(item.ResetDisplay) && item.ResetDisplay.Length <= 80)
                            valid.Add(item);
                    valid.Sort(delegate(QuotaResetEvent left, QuotaResetEvent right) { return right.DetectedAt.CompareTo(left.DetectedAt); });
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    valid.RemoveAll(delegate(QuotaResetEvent item) { return !keys.Add(item.Key); });
                    if (valid.Count > 100) valid.RemoveRange(100, valid.Count - 100);
                    value.Events = valid;
                    try
                    {
                        if (!string.IsNullOrEmpty(value.LastReadingJson))
                        {
                            if (value.LastReadingJson.Length > 4096) throw new InvalidDataException("Saved observation is too large.");
                            var last = QuotaReading.Parse(value.LastReadingJson);
                            if (!value.LastKnownResetAt.HasValue) value.LastKnownResetAt = last.ResetAt;
                        }
                    }
                    catch { value.LastReadingJson = null; value.LastKnownResetAt = null; }
                    return value;
                }
            }
            catch { }
            return new QuotaNotificationState();
        }
        internal bool Observe(string path, QuotaReading value, QuotaReading fallback, bool enabled)
        {
            if (value == null || value.IsWaiting) return false;
            QuotaReading previous = fallback;
            try
            {
                if (!string.IsNullOrEmpty(LastReadingJson))
                {
                    var persisted = QuotaReading.Parse(LastReadingJson);
                    if (previous == null || previous.IsWaiting || persisted.ObservedAt > previous.ObservedAt) previous = persisted;
                }
            }
            catch { }
            bool clockCorrected = previous != null && previous.ObservedAt > DateTimeOffset.UtcNow.AddMinutes(5);
            if (clockCorrected) previous = null;
            if (previous != null && !previous.IsWaiting && value.ObservedAt <= previous.ObservedAt) return false;
            DateTimeOffset? knownReset = clockCorrected ? null : previous != null && previous.ResetAt.HasValue ? previous.ResetAt : LastKnownResetAt;
            string key = value.ResetAt.HasValue ? value.ResetAt.Value.UtcDateTime.ToString("yyyy-MM-ddTHH", CultureInfo.InvariantCulture) :
                "unpublished-window:" + (previous == null ? value.ObservedAt : previous.ObservedAt).UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
            bool reset = QuotaReading.DetectReset(previous, value) ||
                (previous != null && !previous.IsWaiting && knownReset.HasValue && value.ResetAt.HasValue &&
                    value.ResetAt.Value - knownReset.Value > TimeSpan.FromHours(1));
            bool detected = reset && !Events.Exists(delegate(QuotaResetEvent item)
            {
                if (item.Key == key) return true;
                var resetAt = QuotaResetTime.Parse(item.ResetDisplay, item.DetectedAt);
                return value.ResetAt.HasValue && resetAt.HasValue &&
                    (value.ResetAt.Value - resetAt.Value).Duration() <= TimeSpan.FromHours(1);
            });
            var next = new QuotaNotificationState();
            next.Events = new List<QuotaResetEvent>(Events);
            // A metadata gap must not erase the last known window. Once an undated reset is detected,
            // discard that old window so publishing the new date cannot notify a second time.
            next.LastKnownResetAt = value.ResetAt ?? (reset ? null : knownReset);
            next.LastReadingJson = new JavaScriptSerializer().Serialize(new Dictionary<string, object>
            {
                { "version", 1 }, { "remainingPercent", value.RemainingPercent },
                { "resetDisplay", value.ResetDisplay }, { "observedAt", value.ObservedAt.ToString("o") }, { "source", value.Source }
            });
            if (detected)
            {
                next.Events.Insert(0, new QuotaResetEvent { Key = key, DetectedAt = value.ObservedAt,
                    RemainingPercent = value.RemainingPercent, ResetDisplay = value.ResetDisplay, NotificationEnabled = enabled });
                if (next.Events.Count > 100) next.Events.RemoveRange(100, next.Events.Count - 100);
            }
            // Persist before delivering a notification, so restart cannot repeat it.
            QuotaJson.Save(path, next);
            LastReadingJson = next.LastReadingJson;
            LastKnownResetAt = next.LastKnownResetAt;
            Events = next.Events;
            return detected && enabled;
        }
    }
}
