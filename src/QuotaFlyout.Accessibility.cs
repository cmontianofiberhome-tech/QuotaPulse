using System;
using System.Drawing;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal sealed partial class QuotaFlyout
    {
        private Panel extraView;
        private Font extraFont;
        private QuotaPreferences preferences = new QuotaPreferences();
        private QuotaNotificationState notificationHistory = new QuotaNotificationState();
        private Action<QuotaPreferences> preferencesChanged;
        private Label nextRefreshLabel;
        private DateTimeOffset nextRefresh;

        internal void ConfigurePreferences(QuotaPreferences value, Action<QuotaPreferences> changed, QuotaNotificationState history)
        {
            preferences = value;
            preferencesChanged = changed;
            notificationHistory = history;
        }

        internal void SetNextRefresh(DateTimeOffset value)
        {
            nextRefresh = value;
            if (nextRefreshLabel != null && !nextRefreshLabel.IsDisposed)
                nextRefreshLabel.Text = "Next refresh: " + (value <= DateTimeOffset.Now ? "due now" : value.LocalDateTime.ToString("MMM d, h:mm tt"));
        }

        private void CloseExtraView()
        {
            if (extraView != null)
            {
                Controls.Remove(extraView);
                extraView.Dispose();
                extraView = null;
            }
            if (extraFont != null) { extraFont.Dispose(); extraFont = null; }
            nextRefreshLabel = null;
            AcceptButton = null;
        }

        private Panel CreateExtraView(string name, Rectangle bounds)
        {
            CloseExtraView();
            appearanceView = false;
            extraView = new Panel { Dock = DockStyle.Fill, AutoScroll = true, AccessibleName = name };
            Controls.Add(extraView);
            ShowFlyout(bounds);
            extraFont = new Font("Segoe UI Variable Text", 9f * scale * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
            extraView.Font = extraFont;
            return extraView;
        }

        private Label AddLabel(string text, int x, int y, int width, int height)
        {
            var label = new Label { Text = text, AccessibleName = text,
                Bounds = new Rectangle(Scale(x), Scale(y), Scale(width), Scale(height)),
                AutoEllipsis = true };
            extraView.Controls.Add(label);
            return label;
        }

        private Button AddButton(string text, int x, int y, int width, Action action)
        {
            var button = new Button { Text = text, AccessibleName = text,
                Bounds = new Rectangle(Scale(x), Scale(y), Scale(width), Scale(34)), FlatStyle = FlatStyle.Flat };
            button.Click += delegate { action(); };
            extraView.Controls.Add(button);
            return button;
        }

        internal void ShowPreferences(Rectangle bounds)
        {
            CreateExtraView("Refresh and notification preferences", bounds);
            var back = AddButton("Back", 18, 16, 62, delegate { ShowUsage(anchorBounds); });
            AddLabel("Preferences", 96, 23, 214, 28);
            AddLabel("Refresh every (minutes)", 18, 68, 280, 23);
            var interval = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = preferences.RefreshMinutes,
                AccessibleName = "Refresh interval in minutes", AccessibleDescription = "Between 1 and 1440 minutes; default 30.",
                Bounds = new Rectangle(Scale(18), Scale(94), Scale(144), Scale(30)), TabIndex = 1 };
            extraView.Controls.Add(interval);
            AddLabel("1 minute to 24 hours. Default: 30 minutes.", 18, 132, 300, 28);
            var enabled = new CheckBox { Text = "Notify me when the weekly limit resets", Checked = preferences.ResetNotifications,
                AccessibleName = "Weekly reset notifications", Bounds = new Rectangle(Scale(18), Scale(168), Scale(300), Scale(40)), TabIndex = 2 };
            var sound = new CheckBox { Text = "Play a notification sound", Checked = preferences.NotificationSound,
                Enabled = enabled.Checked, AccessibleName = "Notification sound", Bounds = new Rectangle(Scale(18), Scale(209), Scale(300), Scale(30)), TabIndex = 3 };
            enabled.CheckedChanged += delegate { sound.Enabled = enabled.Checked; };
            extraView.Controls.Add(enabled);
            extraView.Controls.Add(sound);
            nextRefreshLabel = AddLabel("", 18, 250, 300, 28);
            SetNextRefresh(nextRefresh);
            var result = AddLabel("History is kept even when notifications are off.", 18, 282, 300, 40);
            var apply = AddButton("Apply", 210, 338, 108, delegate
            {
                try
                {
                    interval.ValidateEditTextForQuota();
                    var value = preferences.Copy();
                    value.RefreshMinutes = (int)interval.Value;
                    value.ResetNotifications = enabled.Checked;
                    value.NotificationSound = sound.Checked;
                    if (preferencesChanged != null) preferencesChanged(value);
                    result.Text = "Saved. Refresh interval: " + value.RefreshMinutes + " minutes.";
                    result.AccessibleName = result.Text;
                    AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
                }
                catch (Exception ex) { result.Text = "Could not save: " + ex.Message; result.AccessibleName = result.Text; }
            });
            back.TabIndex = 0; apply.TabIndex = 4; AcceptButton = apply;
            ThemeExtraView();
            interval.Focus();
        }

        internal void ShowHistory(Rectangle bounds)
        {
            CreateExtraView("Weekly reset history", bounds);
            var back = AddButton("Back", 18, 16, 62, delegate { ShowUsage(anchorBounds); });
            AddLabel("Reset history", 96, 23, 214, 28);
            AddLabel("Latest 100 detected resets, stored on this PC.", 18, 62, 300, 34);
            var list = new ListBox { AccessibleName = "Detected weekly resets", HorizontalScrollbar = true,
                Bounds = new Rectangle(Scale(18), Scale(104), Scale(300), Scale(156)), TabIndex = 1 };
            foreach (var item in notificationHistory.Events) list.Items.Add(item);
            extraView.Controls.Add(list);
            var details = new TextBox { ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None,
                AccessibleName = "Selected reset details", Bounds = new Rectangle(Scale(18), Scale(274), Scale(300), Scale(96)), TabIndex = 2,
                Text = list.Items.Count == 0 ? "No weekly resets detected yet." : "Select a reset to see its details." };
            list.SelectedIndexChanged += delegate
            {
                var item = list.SelectedItem as QuotaResetEvent;
                if (item != null) details.Text = "Detected " + item.DetectedAt.LocalDateTime.ToString("f") + Environment.NewLine +
                    item.RemainingPercent + "% remaining" + Environment.NewLine + "Resets " + item.ResetDisplay + Environment.NewLine +
                    (item.NotificationEnabled ? "Notifications were enabled." : "Notifications were off.");
            };
            extraView.Controls.Add(details);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            ThemeExtraView(); back.TabIndex = 0;
            list.Focus();
        }

        private void ThemeExtraView()
        {
            if (extraView == null) return;
            QuotaTheme theme = QuotaTheme.Current();
            extraView.BackColor = theme.Background;
            foreach (Control child in extraView.Controls)
            {
                child.ForeColor = theme.Text;
                child.BackColor = child is Label || child is CheckBox ? theme.Background : theme.Surface;
            }
        }

        private void RescaleExtraView(float previousScale)
        {
            if (extraView == null || extraView.Controls.Count == 0 || previousScale <= 0f || Math.Abs(previousScale - scale) < 0.0001f) return;
            float ratio = scale / previousScale;
            extraView.SuspendLayout();
            try
            {
                foreach (Control child in extraView.Controls)
                {
                    Rectangle bounds = child.Bounds;
                    child.Bounds = new Rectangle((int)Math.Round(bounds.X * ratio), (int)Math.Round(bounds.Y * ratio),
                        Math.Max(1, (int)Math.Round(bounds.Width * ratio)), Math.Max(1, (int)Math.Round(bounds.Height * ratio)));
                }
                Font previousFont = extraFont;
                extraFont = new Font("Segoe UI Variable Text", 9f * scale * 96f / 72f, FontStyle.Regular, GraphicsUnit.Pixel);
                extraView.Font = extraFont;
                if (previousFont != null) previousFont.Dispose();
            }
            finally { extraView.ResumeLayout(); }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new FlyoutAccessible(this); }

        private string lastAccessibleDescription;
        private void AnnounceUsageChange()
        {
            string description = UsageDescription;
            if (description == lastAccessibleDescription) return;
            lastAccessibleDescription = description;
            if (Visible && IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        private string UsageDescription
        {
            get
            {
                return reading == null || reading.IsWaiting ? "Weekly usage waiting. " + status :
                    (reading.FiveHourPercent.HasValue ? "5-hour " + reading.FiveHourPercent.Value + "% remaining. Resets " + reading.FiveHourReset + ". " : "") + "Weekly " + reading.DisplayText + " remaining. Resets " + reading.ResetDisplay + ". " +
                    (reading.IsStale ? "Stale. " : "Live. ") + "Updated " + reading.UpdatedLabel + ". Credits: " + reading.CreditsDisplay + ". Banked resets: " + reading.AvailableResets + ". " + UsageHistoryDescription + " Source: Codex App Server. " + status;
            }
        }

        private string UsageHistoryDescription
        {
            get
            {
                var points = ChartPoints(DateTimeOffset.Now);
                string range = preferences.ChartHours == 168 ? "7 days" : preferences.ChartHours + " hours";
                if (points.Count == 0) return "Usage history: no recorded readings in the last " + range + ".";
                string description = "Usage history: last " + range + ". ";
                if (preferences.ShowWeekly)
                {
                    var first = points[0]; var last = points[points.Count - 1];
                    description += points.Count + " recorded readings. Weekly first " + first.Percent + "% at " + first.At.LocalDateTime.ToString("MMM d, h:mm tt") +
                        "; latest " + last.Percent + "% at " + last.At.LocalDateTime.ToString("MMM d, h:mm tt") + ". " + points.FindAll(p => p.Reset).Count + " detected reset markers. ";
                }
                if (preferences.ShowFiveHour)
                {
                    var first = points.Find(p => p.FiveHourPercent.HasValue);
                    var last = points.FindLast(p => p.FiveHourPercent.HasValue);
                    description += first == null ? "No 5-hour readings. " :
                        "5-hour first " + first.FiveHourPercent + "% at " + first.At.LocalDateTime.ToString("MMM d, h:mm tt") +
                        "; latest " + last.FiveHourPercent + "% at " + last.At.LocalDateTime.ToString("MMM d, h:mm tt") + ". ";
                }
                return description + points.FindAll(p => p.BreakBefore).Count + " clock-change gaps.";
            }
        }

        private string ActionName(int index)
        {
            if (!appearanceView) return new[] { "Refresh", AccountButtonLabel, "Quit", "Appearance settings", "Preferences", "Reset history", "Last 5 hours", "Last 24 hours", "Last 7 days", "Show weekly line", "Show 5-hour line" }[index];
            return new[] { "Back to usage", "Minimal style", "Circular style", "Bar style", "Automatic colors", "Windows accent colors", "Panel transparency" }[index];
        }

        private sealed class FlyoutAccessible : ControlAccessibleObject
        {
            private readonly QuotaFlyout owner;
            public FlyoutAccessible(QuotaFlyout owner) : base(owner) { this.owner = owner; }
            public override string Name { get { return owner.extraView != null ? owner.extraView.AccessibleName : owner.appearanceView ? "QuotaPulse appearance" : "QuotaPulse weekly usage"; } set { } }
            public override string Value { get { return owner.UsageDescription; } }
            public override int GetChildCount() { return owner.extraView != null ? base.GetChildCount() : owner.ActionCount + 1; }
            public override AccessibleObject GetChild(int index)
            {
                if (owner.extraView != null) return base.GetChild(index);
                return index >= 0 && index < owner.ActionCount + 1 ? new FlyoutItem(owner, index - 1) : null;
            }
            public override AccessibleObject GetFocused() { return owner.extraView != null ? base.GetFocused() : GetChild(owner.focusedAction + 1); }
            public override AccessibleObject HitTest(int x, int y)
            {
                if (owner.extraView != null) return base.HitTest(x, y);
                for (int i = 1; i < owner.ActionCount + 1; i++) if (GetChild(i).Bounds.Contains(x, y)) return GetChild(i);
                return Bounds.Contains(x, y) ? this : null;
            }
        }

        private sealed class FlyoutItem : AccessibleObject
        {
            private readonly QuotaFlyout owner;
            private readonly int index;
            public FlyoutItem(QuotaFlyout owner, int index) { this.owner = owner; this.index = index; }
            public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
            public override string Name { get { return index < 0 ? owner.UsageDescription : owner.ActionName(index); } set { } }
            private bool IsTransparency { get { return owner.appearanceView && index == 6; } }
            private bool IsRange { get { return !owner.appearanceView && index >= 6 && index <= 8; } }
            public override string Value
            {
                get { return IsTransparency ? owner.settings.PanelTransparency + "%" : index < 0 ? owner.UsageDescription : Name; }
                set
                {
                    int percent;
                    if (IsTransparency && int.TryParse((value ?? "").Trim().TrimEnd('%'), out percent) && percent >= 0 && percent <= 50)
                        owner.SetPanelTransparency(percent);
                }
            }
            public override string Description { get { return IsTransparency ? "Panel transparency, 0 to 50 percent. Arrow keys change by 5; Home is opaque; End is 50 percent. High contrast always displays an opaque panel without changing this choice." : base.Description; } }
            public override AccessibleRole Role { get { return !owner.appearanceView && index >= 9 ? AccessibleRole.CheckButton : IsTransparency ? AccessibleRole.Slider : index < 0 ? AccessibleRole.StaticText : IsRange || (owner.appearanceView && index > 0) ? AccessibleRole.RadioButton : AccessibleRole.PushButton; } }
            public override Rectangle Bounds { get { return owner.RectangleToScreen(index < 0 ? new Rectangle(owner.Scale(20), owner.Scale(78), owner.Scale(owner.appearanceView ? 296 : 360), owner.Scale(owner.appearanceView ? 158 : 442)) : owner.ActionRectangle(index)); } }
            public override string DefaultAction { get { return index < 0 ? "" : "Activate"; } }
            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates state = owner.Visible ? AccessibleStates.None : AccessibleStates.Invisible;
                    if (index < 0) return state | AccessibleStates.ReadOnly;
                    state |= AccessibleStates.Focusable;
                    if (owner.ContainsFocus && index == owner.focusedAction) state |= AccessibleStates.Focused;
                    if (IsRange && owner.preferences.ChartHours == ChartRanges[index - 6]) state |= AccessibleStates.Checked;
                    if (!owner.appearanceView && ((index == 9 && owner.preferences.ShowWeekly) ||
                        (index == 10 && owner.preferences.ShowFiveHour))) state |= AccessibleStates.Checked;
                    if (owner.appearanceView && owner.settings != null &&
                        ((index >= 1 && index <= 3 && (int)owner.settings.WidgetStyle == index - 1) ||
                        (index >= 4 && index <= 5 && (int)owner.settings.ColorMode == index - 4))) state |= AccessibleStates.Checked;
                    return state;
                }
            }
            public override void DoDefaultAction() { if (index >= 0) { owner.focusedAction = index; owner.InvokeAction(index); owner.Invalidate(); } }
            public override void Select(AccessibleSelection flags)
            {
                if (index >= 0) { owner.focusedAction = index; owner.Focus(); owner.Invalidate(); owner.AccessibilityNotifyClients(AccessibleEvents.Focus, index + 1); }
            }
            public override AccessibleObject Navigate(AccessibleNavigation direction)
            {
                int child = index + 1;
                if (direction == AccessibleNavigation.Next) return Parent.GetChild(child + 1);
                if (direction == AccessibleNavigation.Previous) return Parent.GetChild(child - 1);
                return null;
            }
        }
    }

    internal static class QuotaNumericExtensions
    {
        internal static void ValidateEditTextForQuota(this NumericUpDown input)
        {
            decimal value;
            if (!decimal.TryParse(input.Text, out value) || value != decimal.Truncate(value) || value < input.Minimum || value > input.Maximum)
                throw new InvalidOperationException("Enter a whole number from 1 to 1440 minutes.");
            input.Value = value;
        }
    }
}
