using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CommStudio
{
    internal sealed class MqttWorkspaceControl : UserControl
    {
        private readonly MqttSession session = new MqttSession();
        private readonly MqttProfilesControl profiles;
        private readonly string messagesPath;
        private readonly string historyDirectory;
        private MqttHistoryStore history, sessionHistory;
        private string historyProfileId;
        private string sessionName;
        private bool historyErrorShown;
        private Label logCaption;
        private TextBox logFilter;
        private Button filterButton;
        private ErrorProvider filterErrors;
        private List<SavedMqttMessage> messages;
        private bool messagesLoadFailed;
        private bool refreshingMessages;
        private bool transportBusy;
        private bool darkMode;
        private bool connectionCollapsed;
        private int expandedConnectionHeight;
        private float interfaceFontScale = 1F;
        private SplitContainer connectionSplit;
        private SplitContainer publishSplit;
        private SplitContainer communicationSplit;
        private ListBox subscribedTopics;
        private CheckedListBox ignoreRules;
        private bool refreshingIgnoreRules;
        private ToolTip ignoreRuleToolTip;
        private Timer ignoreRuleHoverTimer;
        private int hoveredIgnoreRule = -1;
        private TextBox ignoreRule;
        private TextBox subscriptionTopic;
        private Button subscribeButton;
        private Button unsubscribeButton;
        private MqttLogControl mqttLog;
        private ComboBox logFormat;
        private ComboBox savedMessages;
        private TextBox publishTopic;
        private JsonMessageTextBox publishMessage;
        private Font publishFont;
        private Button sendButton;
        private Button compressButton;
        private Button beautifyButton;
        private Button randomReferenceIdButton;
        private Button saveMessageButton;
        private Button updateMessageButton;
        private Button deleteMessageButton;
        private Action updatePublishHeaderLayout;
        public event Action StateChanged;
        public bool IsConnected { get { return session.IsConnected; } }
        public bool IsActive { get { return session.IsActive || transportBusy; } }
        public bool IsReconnecting { get { return session.IsReconnecting; } }
        public string LogDisplayFormat
        {
            get { return mqttLog.DisplayFormat.ToString(); }
            set { logFormat.SelectedIndex = value == "Json" ? 1 : value == "Hex" ? 2 : 0; }
        }

        public MqttWorkspaceControl(MqttProfilesControl profiles) : this(profiles, SavedMqttMessageStore.DefaultPath,
            System.IO.Path.Combine(System.IO.Path.GetDirectoryName(SavedMqttMessageStore.DefaultPath), "mqtt-history")) { }
        internal MqttWorkspaceControl(MqttProfilesControl profileControl, string path)
            : this(profileControl, path, path + ".history") { }
        private MqttWorkspaceControl(MqttProfilesControl profileControl, string path, string historyPath)
        {
            profiles = profileControl;
            messagesPath = path;
            historyDirectory = historyPath;
            Dock = DockStyle.Fill;
            BuildWorkspace();
            profiles.ProfileChanged += ProfileChanged;
            mqttLog.SaveChange = SaveLogChange;
            session.MessageLogged += delegate(string direction, string topic, string text)
            {
                if (direction == "RX" || direction == "TX") return;
                MqttHistoryStore target = sessionHistory;
                MqttLogEntry entry = new MqttLogEntry(direction, topic, System.Text.Encoding.UTF8.GetBytes(text ?? ""), 0, false);
                Post(delegate { RecordSessionEntry(target, entry); });
            };
            session.PayloadLogged += delegate(string direction, string topic, byte[] bytes, int qos, bool retain)
            {
                MqttHistoryStore target = sessionHistory;
                MqttLogEntry entry = new MqttLogEntry(direction, topic, bytes, qos, retain);
                Post(delegate { RecordSessionEntry(target, entry); });
            };
            session.StateChanged += delegate { Post(UpdateState); };
            try { messages = SavedMqttMessageStore.Load(messagesPath); }
            catch (Exception)
            {
                messages = new List<SavedMqttMessage>();
                messagesLoadFailed = true;
                AppendLog("ERR", "", "Kayıtlı mesajlar okunamadı. Mevcut dosyanın üzerine yazılmayacak.");
            }
            RefreshSavedMessages(null);
            ProfileChanged();
        }

        private void ProfileChanged()
        {
            RefreshIgnoreRules();
            string id = profiles.SelectedProfileId;
            if (id != historyProfileId)
            {
                historyProfileId = id;
                historyErrorShown = false;
                history = id == null ? null : new MqttHistoryStore(historyDirectory, id);
                logCaption.AccessibleDescription = "";
                mqttLog.LoadEntries(new MqttLogEntry[0]);
                if (history != null)
                    try { mqttLog.LoadEntries(history.Load()); }
                    catch (Exception exception) { ReportHistoryError(exception); }
            }
            UpdateState();
        }
        private bool SaveLogChange(string operation, MqttLogEntry entry)
        { return SaveHistory(history, operation, entry); }
        private bool SaveHistory(MqttHistoryStore target, string operation, MqttLogEntry entry)
        {
            if (target == null) return true;
            try { target.Append(operation, entry); return true; }
            catch (Exception exception) { ReportHistoryError(exception); return false; }
        }
        private void ReportHistoryError(Exception exception)
        {
            logCaption.AccessibleDescription = exception.Message;
            if (!historyErrorShown)
            {
                historyErrorShown = true;
                mqttLog.AddEntry(new MqttLogEntry("ERR", "", System.Text.Encoding.UTF8.GetBytes("MQTT geçmişi kullanılamıyor: " + exception.Message), 0, false), false);
            }
            UpdateLogCaption();
        }
        private void UpdateLogCaption()
        {
            logCaption.Text = "COMMUNICATION LOG" + (IsConnected && !String.IsNullOrEmpty(sessionName) ? " · " + sessionName : "") +
                (historyErrorShown ? " · Geçmiş kaydedilemiyor" : "") +
                (mqttLog.SelectedCardCount > 0 ? " · " + mqttLog.SelectedCardCount + " kart seçildi" : "");
        }
        private void RecordSessionEntry(MqttHistoryStore target, MqttLogEntry entry)
        {
            if (target == null || target.ProfileId == historyProfileId) mqttLog.AddEntry(entry);
            else SaveHistory(target, "add", entry);
        }

        private void BuildWorkspace()
        {
            connectionSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                Size = new Size(900, 600), SplitterWidth = 6, FixedPanel = FixedPanel.Panel1,
                Panel1MinSize = 100, Panel2MinSize = 332, SplitterDistance = 190 };
            profiles.UseCompactLayout();
            profiles.Visible = true;
            connectionSplit.Panel1.Controls.Add(profiles);
            publishSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                Size = new Size(900, 440), SplitterWidth = 6, FixedPanel = FixedPanel.Panel2,
                Panel1MinSize = 110, Panel2MinSize = 216, SplitterDistance = 214 };
            communicationSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical,
                Size = new Size(900, 240), SplitterWidth = 6, FixedPanel = FixedPanel.Panel1,
                Panel1MinSize = 160, Panel2MinSize = 240, SplitterDistance = 190, IsSplitterFixed = true };
            communicationSplit.Panel1.Controls.Add(BuildSubscriptions());
            communicationSplit.Panel2.Controls.Add(BuildLog());
            publishSplit.Panel1.Controls.Add(communicationSplit);
            publishSplit.Panel2.Controls.Add(BuildPublish());
            connectionSplit.Panel2.Controls.Add(publishSplit);
            connectionSplit.SizeChanged += delegate
            {
                if (connectionSplit.Panel1Collapsed) return;
                int maximum = connectionSplit.Height - connectionSplit.SplitterWidth - connectionSplit.Panel2MinSize;
                if (maximum >= connectionSplit.Panel1MinSize && connectionSplit.SplitterDistance > maximum)
                    connectionSplit.SplitterDistance = maximum;
            };
            publishSplit.SizeChanged += delegate
            {
                int maximum = publishSplit.Height - publishSplit.SplitterWidth - publishSplit.Panel2MinSize;
                if (maximum >= publishSplit.Panel1MinSize)
                    publishSplit.SplitterDistance = Math.Max(publishSplit.Panel1MinSize, Math.Min(publishSplit.SplitterDistance, maximum));
            };
            Controls.Add(connectionSplit);
        }

        private static TableLayoutPanel CreateLayout(int rows)
        {
            TableLayoutPanel panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows,
                Padding = new Padding(8, 3, 8, 5), Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }
        private static Button Button(string title)
        {
            Button button = new Button { Text = title, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand, Margin = new Padding(3, 1, 3, 1) };
            button.FlatAppearance.BorderSize = 0;
            button.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (button.Enabled) return;
                e.Graphics.Clear(button.BackColor);
                TextRenderer.DrawText(e.Graphics, button.Text, button.Font, button.ClientRectangle,
                    button.BackColor.GetBrightness() < 0.5F ? Color.FromArgb(170, 170, 170) : Color.FromArgb(110, 110, 110),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            return button;
        }
        private static Label Caption(string title)
        { return new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }; }

        private Control BuildSubscriptions()
        {
            Panel scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            TableLayoutPanel panel = CreateLayout(8);
            panel.Dock = DockStyle.Top;
            panel.Height = 300;
            scroll.Controls.Add(panel);
            scroll.SizeChanged += delegate { panel.Height = Math.Max(300, scroll.ClientSize.Height); };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.Controls.Add(Caption("ABONE OLUNAN TOPIC'LER"), 0, 0);
            subscriptionTopic = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Abone olunacak topic" };
            panel.Controls.Add(subscriptionTopic, 0, 1);
            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            subscribeButton = Button("Abone ol");
            unsubscribeButton = Button("Kaldır");
            subscribeButton.Click += async delegate { await RunOperation(async delegate
                { await session.SubscribeAsync(subscriptionTopic.Text); profiles.UpdateSubscriptions(session.Subscriptions); UpdateState(); }); };
            unsubscribeButton.Click += async delegate
            {
                string topic = subscribedTopics.SelectedItem as string;
                if (topic != null) await RunOperation(async delegate
                    { await session.UnsubscribeAsync(topic); profiles.UpdateSubscriptions(session.Subscriptions); UpdateState(); });
            };
            actions.Controls.Add(subscribeButton, 0, 0);
            actions.Controls.Add(unsubscribeButton, 1, 0);
            panel.Controls.Add(actions, 0, 2);
            subscribedTopics = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false,
                HorizontalScrollbar = true, AccessibleName = "Abone olunan topic listesi" };
            subscribedTopics.SelectedIndexChanged += delegate { unsubscribeButton.Enabled = IsConnected && subscribedTopics.SelectedIndex >= 0; };
            panel.Controls.Add(subscribedTopics, 0, 3);
            panel.Controls.Add(Caption("IGNORE LİSTESİ"), 0, 4);
            ignoreRule = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Ignore koşulu: device.serialNumber: 111111" };
            panel.Controls.Add(ignoreRule, 0, 5);
            TableLayoutPanel ignoreActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            ignoreActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            ignoreActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Button addIgnore = Button("Ekle"), removeIgnore = Button("Kaldır");
            addIgnore.Click += delegate { AddIgnoreRule(); };
            ignoreRule.KeyDown += delegate(object sender, KeyEventArgs e)
            { if (e.KeyCode == Keys.Enter) { AddIgnoreRule(); e.Handled = e.SuppressKeyPress = true; } };
            removeIgnore.Enabled = false;
            removeIgnore.Click += delegate
            {
                if (ignoreRules.SelectedIndex < 0) return;
                List<string> rules = new List<string>(profiles.GetIgnoreRules());
                rules.RemoveAt(ignoreRules.SelectedIndex);
                SaveIgnoreRules(rules);
            };
            ignoreActions.Controls.Add(addIgnore, 0, 0); ignoreActions.Controls.Add(removeIgnore, 1, 0);
            panel.Controls.Add(ignoreActions, 0, 6);
            ignoreRules = new CheckboxClickListBox { Dock = DockStyle.Fill, IntegralHeight = false,
                HorizontalScrollbar = true, CheckOnClick = true, AccessibleName = "Ignore listesi",
                AccessibleDescription = "Yalnızca işaretli kurallarla eşleşen mesajlar gizlenir." };
            ignoreRuleToolTip = new ToolTip { ShowAlways = false, UseAnimation = false, UseFading = false };
            ignoreRuleHoverTimer = new Timer { Interval = 1000 };
            ignoreRuleHoverTimer.Tick += delegate
            {
                ignoreRuleHoverTimer.Stop();
                Point point = ignoreRules.PointToClient(Cursor.Position);
                if (hoveredIgnoreRule < 0 || GetOverflowingIgnoreRule(point) != hoveredIgnoreRule)
                { ResetIgnoreRuleToolTip(); return; }
                ignoreRuleToolTip.Show(ignoreRules.Items[hoveredIgnoreRule].ToString(), ignoreRules,
                    point.X + 12, point.Y + 20, 10000);
            };
            ignoreRules.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                int index = GetOverflowingIgnoreRule(e.Location);
                if (index == hoveredIgnoreRule) return;
                ResetIgnoreRuleToolTip();
                hoveredIgnoreRule = index;
                if (index >= 0) ignoreRuleHoverTimer.Start();
            };
            ignoreRules.MouseLeave += delegate { ResetIgnoreRuleToolTip(); };
            ignoreRules.MouseDown += delegate { ResetIgnoreRuleToolTip(); };
            ignoreRules.MouseWheel += delegate { ResetIgnoreRuleToolTip(); };
            ignoreRules.SizeChanged += delegate { ResetIgnoreRuleToolTip(); };
            ignoreRules.VisibleChanged += delegate { ResetIgnoreRuleToolTip(); };
            ignoreRules.ItemCheck += IgnoreRuleItemCheck;
            ignoreRules.FontChanged += delegate { UpdateIgnoreRulesExtent(); };
            ignoreRules.HandleCreated += delegate { UpdateIgnoreRulesExtent(); };
            ignoreRules.SelectedIndexChanged += delegate { removeIgnore.Enabled = ignoreRules.SelectedIndex >= 0; };
            panel.Controls.Add(ignoreRules, 0, 7);
            return scroll;
        }

        private void AddIgnoreRule()
        {
            string rule = ignoreRule.Text.Trim();
            try { MqttFilter.Compile(rule, true); }
            catch (FormatException exception) { filterErrors.SetError(ignoreRule, exception.Message); return; }
            List<string> rules = new List<string>(profiles.GetIgnoreRules());
            if (!rules.Contains(rule)) rules.Add(rule);
            if (SaveIgnoreRules(rules)) { ignoreRule.Clear(); filterErrors.SetError(ignoreRule, ""); }
        }
        private sealed class CheckboxClickListBox : CheckedListBox
        {
            private bool suppressMouseCheck;

            public override int ItemHeight
            {
                get { return base.ItemHeight + Math.Max(8, Font.Height / 2); }
                set { }
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern int GetScrollPos(IntPtr window, int bar);

            private bool IsCheckboxAt(Point point)
            {
                int index = IndexFromPoint(point);
                if (index < 0 || !ClientRectangle.Contains(point)) return false;
                Rectangle row = GetItemRectangle(index);
                row.X = -GetScrollPos(Handle, 0);
                using (Graphics graphics = CreateGraphics())
                    return GetCheckboxBounds(row, graphics).Contains(point);
            }

            private Rectangle GetCheckboxBounds(Rectangle row, Graphics graphics)
            {
                int size = 13;
                if (Application.RenderWithVisualStyles)
                    size = CheckBoxRenderer.GetGlyphSize(graphics,
                        System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal).Width;
                return new Rectangle(row.Left + 1, row.Top + Math.Max((row.Height - size) / 2, 0), size, size);
            }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= Items.Count) return;
                e.DrawBackground();
                Rectangle checkbox = GetCheckboxBounds(e.Bounds, e.Graphics);
                bool isChecked = GetItemChecked(e.Index);
                if (Application.RenderWithVisualStyles)
                    CheckBoxRenderer.DrawCheckBox(e.Graphics, checkbox.Location, isChecked
                        ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
                        : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal);
                else ControlPaint.DrawCheckBox(e.Graphics, checkbox, isChecked ? ButtonState.Checked : ButtonState.Normal);
                Rectangle text = new Rectangle(checkbox.Right + 3, e.Bounds.Top,
                    Math.Max(0, e.Bounds.Right - checkbox.Right - 3), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, e.ForeColor,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.PreserveGraphicsClipping);
                e.DrawFocusRectangle();
            }

            protected override void WndProc(ref Message message)
            {
                // Native selection notifications can toggle an already selected row even
                // with CheckOnClick disabled. Handle text double-clicks explicitly below.
                bool previous = suppressMouseCheck;
                int doubleClickedRow = -1;
                if (message.Msg == 0x0201 || message.Msg == 0x0202 || message.Msg == 0x0203)
                {
                    long coordinates = message.LParam.ToInt64();
                    Point point = new Point((short)(coordinates & 0xffff), (short)((coordinates >> 16) & 0xffff));
                    suppressMouseCheck = !IsCheckboxAt(point);
                    if (message.Msg == 0x0203 && suppressMouseCheck && ClientRectangle.Contains(point))
                        doubleClickedRow = IndexFromPoint(point);
                }
                try { base.WndProc(ref message); }
                finally { suppressMouseCheck = previous; }
                if (doubleClickedRow >= 0 && doubleClickedRow < Items.Count)
                    SetItemChecked(doubleClickedRow, !GetItemChecked(doubleClickedRow));
            }

            protected override void OnItemCheck(ItemCheckEventArgs e)
            {
                if (suppressMouseCheck) { e.NewValue = e.CurrentValue; return; }
                base.OnItemCheck(e);
            }
        }
        private bool SaveIgnoreRules(List<string> rules)
        {
            try { profiles.UpdateIgnoreRules(rules.ToArray()); RefreshIgnoreRules(); return true; }
            catch (Exception exception) { filterErrors.SetError(ignoreRule, "Ignore listesi kaydedilemedi: " + exception.Message); return false; }
        }
        private void RefreshIgnoreRules()
        {
            string[] rules = profiles.GetIgnoreRules();
            HashSet<string> disabled = new HashSet<string>(profiles.GetDisabledIgnoreRules());
            refreshingIgnoreRules = true;
            ignoreRules.BeginUpdate();
            try
            {
                ignoreRules.Items.Clear();
                foreach (string rule in rules) ignoreRules.Items.Add(rule, !disabled.Contains(rule));
                UpdateIgnoreRulesExtent();
            }
            finally { ignoreRules.EndUpdate(); refreshingIgnoreRules = false; }
            ApplyIgnoreRules(rules, disabled);
        }
        private void IgnoreRuleItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (refreshingIgnoreRules) return;
            string[] rules = profiles.GetIgnoreRules();
            HashSet<string> disabled = new HashSet<string>(profiles.GetDisabledIgnoreRules());
            if (e.NewValue == CheckState.Checked) disabled.Remove(rules[e.Index]);
            else disabled.Add(rules[e.Index]);
            try { profiles.UpdateIgnoreRules(rules, new List<string>(disabled).ToArray()); }
            catch (Exception exception)
            {
                e.NewValue = e.CurrentValue;
                filterErrors.SetError(ignoreRule, "Ignore listesi kaydedilemedi: " + exception.Message);
                return;
            }
            // ItemCheck fires before CheckedItems reflects the new state.
            ApplyIgnoreRules(rules, disabled);
        }
        private void UpdateIgnoreRulesExtent()
        {
            ResetIgnoreRuleToolTip();
            int width = 0;
            using (Graphics graphics = ignoreRules.CreateGraphics())
            {
                foreach (object item in ignoreRules.Items)
                    width = Math.Max(width, MeasureIgnoreRuleWidth(graphics, item.ToString()));
            }
            ignoreRules.HorizontalExtent = width;
        }
        private int MeasureIgnoreRuleWidth(Graphics graphics, string rule)
        {
            return TextRenderer.MeasureText(graphics, rule, ignoreRules.Font,
                Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width
                + ignoreRules.ItemHeight + (int)Math.Ceiling(12 * graphics.DpiX / 96F);
        }
        private int GetOverflowingIgnoreRule(Point point)
        {
            if (!ignoreRules.ClientRectangle.Contains(point)) return -1;
            int index = ignoreRules.IndexFromPoint(point);
            if (index < 0) return -1;
            using (Graphics graphics = ignoreRules.CreateGraphics())
                return MeasureIgnoreRuleWidth(graphics, ignoreRules.Items[index].ToString()) > ignoreRules.ClientSize.Width
                    ? index : -1;
        }
        private void ResetIgnoreRuleToolTip()
        {
            hoveredIgnoreRule = -1;
            if (ignoreRuleHoverTimer != null) ignoreRuleHoverTimer.Stop();
            if (ignoreRuleToolTip != null) ignoreRuleToolTip.Hide(ignoreRules);
        }
        private void ApplyIgnoreRules(string[] rules, HashSet<string> disabled)
        {
            List<string> valid = new List<string>();
            string error = "";
            foreach (string rule in rules)
            {
                if (disabled.Contains(rule)) continue;
                try { MqttFilter.Compile(rule, true); valid.Add(rule); }
                catch (FormatException exception) { error = "Geçersiz kayıtlı kural uygulanmadı: " + exception.Message; }
            }
            mqttLog.SetIgnoreRules(valid);
            filterErrors.SetError(ignoreRule, error);
        }

        private Control BuildLog()
        {
            TableLayoutPanel panel = CreateLayout(3);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            logFormat = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = Padding.Empty, DropDownWidth = 150, FlatStyle = FlatStyle.Flat, AccessibleName = "Tüm MQTT mesajlarının gösterim biçimi" };
            logFormat.Items.AddRange(new object[] { "Plain Text", "JSON", "Hex" });
            logFormat.SelectedIndex = 0;
            header.Controls.Add(logFormat, 0, 0);
            logFilter = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Topic veya mesaj içeriğinde ara", Margin = new Padding(6, 0, 20, 0) };
            filterErrors = new ErrorProvider(this) { BlinkStyle = ErrorBlinkStyle.NeverBlink };
            filterButton = Button("Filtrele");
            filterButton.Click += delegate { ApplyLogFilter(); };
            logFilter.KeyDown += delegate(object sender, KeyEventArgs e)
            { if (e.KeyCode == Keys.Enter) { ApplyLogFilter(); e.Handled = e.SuppressKeyPress = true; } };
            header.Controls.Add(logFilter, 1, 0);
            header.Controls.Add(filterButton, 2, 0);
            TableLayoutPanel title = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            title.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
            title.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            title.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            logCaption = Caption("COMMUNICATION LOG");
            logCaption.AutoEllipsis = true;
            logCaption.UseMnemonic = false;
            title.Controls.Add(logCaption, 0, 0);
            Button filterHelp = Button("?");
            filterHelp.AccessibleName = "Filtre sorgusu örnekleri";
            filterHelp.Click += delegate
            {
                MessageBox.Show(this, "İki koşul birlikte:\nserialNumber:12345 AND function:heartbeat\n\n" +
                    "Bir değeri hariç tut:\nNOT serialNumber:12345\n\n" +
                    "Sözcüklerden herhangi biri:\n12345 OR abcde\n\n" +
                    "İç içe alan:\ndevice.serialNumber:12345\n\n" +
                    "Koşulları grupla:\n(12345 OR abcde) AND function:heartbeat\n\n" +
                    "Alan:değer tam eşleşir; alan adı tek başınaysa JSON içinde her seviyede aranır. " +
                    "Sözcükler topic ve içerikte aranır. Boşlukla ayrılan sözcükler AND sayılır. " +
                    "Bir ifadeyi birlikte aramak için çift tırnak kullanın: \"hello world\".\n\n" +
                    "Büyük/küçük harf fark etmez. NOT, alanı bulunmayan mesajları da kapsar. " +
                    "Öncelik: NOT, AND, OR. Boş filtre bütün mesajları gösterir.", "Filtre örnekleri", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            title.Controls.Add(filterHelp, 1, 0);
            CheckBox wrap = new CheckBox { Text = "Word wrap", Checked = false, Dock = DockStyle.Fill, Margin = Padding.Empty };
            Button clear = Button("Clear");
            title.Controls.Add(wrap, 2, 0);
            title.Controls.Add(clear, 3, 0);
            mqttLog = new MqttLogControl();
            mqttLog.CardSelectionChanged += UpdateLogCaption;
            logFormat.SelectedIndexChanged += delegate { mqttLog.SetDisplayFormat((MqttPayloadFormat)logFormat.SelectedIndex); };
            wrap.CheckedChanged += delegate { mqttLog.WordWrap = wrap.Checked; };
            clear.Click += delegate { mqttLog.Clear(); };
            panel.Controls.Add(title, 0, 0);
            panel.Controls.Add(header, 0, 1);
            panel.Controls.Add(mqttLog, 0, 2);
            return panel;
        }

        private void ApplyLogFilter()
        {
            try { mqttLog.SetFilter(logFilter.Text); filterErrors.SetError(logFilter, ""); }
            catch (FormatException exception) { filterErrors.SetError(logFilter, exception.Message + " Mevcut filtre korundu."); }
        }

        private Control BuildPublish()
        {
            TableLayoutPanel panel = CreateLayout(3);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.Controls.Add(Caption("PUBLISH"), 0, 0);
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3,
                RowCount = 2, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            TableLayoutPanel savedRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
            savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68));
            savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            savedRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            savedMessages = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, DropDownWidth = 460, AccessibleName = "Kayıtlı MQTT mesajları" };
            savedMessages.SelectedIndexChanged += delegate { SelectSavedMessage(); };
            saveMessageButton = Button("Kaydet");
            updateMessageButton = Button("Güncelle");
            deleteMessageButton = Button("Sil");
            saveMessageButton.Click += delegate
            {
                string name = AskMessageName();
                if (name != null) SaveNewMessage(name);
            };
            updateMessageButton.Click += delegate { UpdateSavedMessage(); };
            deleteMessageButton.Click += delegate { DeleteSavedMessage(); };
            savedRow.Controls.Add(Caption("Kayıtlar"), 0, 0);
            savedRow.Controls.Add(savedMessages, 1, 0);
            savedRow.Controls.Add(saveMessageButton, 2, 0);
            savedRow.Controls.Add(updateMessageButton, 3, 0);
            savedRow.Controls.Add(deleteMessageButton, 4, 0);
            TableLayoutPanel topicRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            topicRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            topicRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            topicRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            publishTopic = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Publish topic" };
            topicRow.Controls.Add(Caption("Topic"), 0, 0);
            topicRow.Controls.Add(publishTopic, 1, 0);
            header.Controls.Add(topicRow, 0, 0);
            header.SetColumnSpan(topicRow, 3);
            header.Controls.Add(savedRow, 0, 1);
            header.SetColumnSpan(savedRow, 3);
            panel.Controls.Add(header, 0, 1);
            bool arrangingHeader = false;
            updatePublishHeaderLayout = delegate
            {
                if (arrangingHeader) return;
                // Use a scaled layout dimension so the breakpoint also follows UI font sizing.
                float scale = panel.RowStyles[0].Height / 22F;
                bool inline = header.ClientSize.Width >= 1000F * scale;
                float height = (inline ? 30F : 60F) * scale;
                float topicWidth = (float)Math.Round(header.ClientSize.Width * .36F);
                float gapWidth = inline ? (float)Math.Round(Math.Max(0,
                    topicWidth - topicRow.ColumnStyles[0].Width - publishTopic.Margin.Horizontal) / 2F) : 0;
                if (header.GetRow(savedRow) == (inline ? 0 : 1) &&
                    Math.Abs(header.ColumnStyles[0].Width - topicWidth) < .1F &&
                    Math.Abs(header.ColumnStyles[1].Width - gapWidth) < .1F &&
                    Math.Abs(panel.RowStyles[1].Height - height) < .1F) return;
                arrangingHeader = true;
                panel.SuspendLayout();
                header.SuspendLayout();
                try
                {
                    header.SetColumnSpan(savedRow, inline ? 1 : 3);
                    header.SetColumnSpan(topicRow, inline ? 1 : 3);
                    header.SetCellPosition(savedRow, new TableLayoutPanelCellPosition(inline ? 2 : 0, inline ? 0 : 1));
                    header.ColumnStyles[0].Width = topicWidth;
                    header.ColumnStyles[1].Width = gapWidth;
                    header.RowStyles[0].Height = inline ? 100 : 50;
                    header.RowStyles[1].Height = inline ? 0 : 50;
                    panel.RowStyles[1].Height = height;
                }
                finally
                {
                    header.ResumeLayout(true);
                    panel.ResumeLayout(true);
                    arrangingHeader = false;
                }
            };
            bool headerLayoutPending = false;
            EventHandler scheduleHeaderLayout = delegate
            {
                if (!header.IsHandleCreated || headerLayoutPending) return;
                headerLayoutPending = true;
                // Reflow after the current layout pass; changing rows during it leaves stale heights.
                header.BeginInvoke(new MethodInvoker(delegate
                {
                    headerLayoutPending = false;
                    if (!header.IsDisposed) updatePublishHeaderLayout();
                }));
            };
            header.SizeChanged += scheduleHeaderLayout;
            header.HandleCreated += scheduleHeaderLayout;
            TableLayoutPanel messageRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            messageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            messageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            messageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
            messageRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            publishFont = new Font("Consolas", 10F);
            publishMessage = new JsonMessageTextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, MaxLength = 0,
                ScrollBars = ScrollBars.Vertical, Font = publishFont, AccessibleName = "Publish mesajı" };
            sendButton = Button("Gönder");
            sendButton.Click += async delegate { await PublishAsync(); };
            compressButton = Button("Compress");
            beautifyButton = Button("Beautify");
            randomReferenceIdButton = Button("Random Reference");
            randomReferenceIdButton.Click += delegate
            {
                if (!ValidatePublishJson()) return;
                string updated;
                if (JsonSyntaxValidator.TryRandomizeReferenceId(publishMessage.Text, out updated))
                {
                    publishMessage.ReplaceAllWithUndo(updated);
                    publishMessage.Focus();
                }
                else AppendLog("ERR", "", "MASS komutu için device, function ve tek bir metin referenceId alanı bulunmalıdır.");
            };
            compressButton.Click += delegate { FormatPublishJson(false); };
            beautifyButton.Click += delegate { FormatPublishJson(true); };
            TableLayoutPanel messageActions = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
            messageActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            messageActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < 3; i++) messageActions.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            messageActions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            messageActions.Controls.Add(sendButton, 0, 0);
            messageActions.SetColumnSpan(sendButton, 2);
            messageActions.Controls.Add(compressButton, 0, 1);
            messageActions.Controls.Add(beautifyButton, 1, 1);
            messageActions.Controls.Add(randomReferenceIdButton, 0, 2);
            messageActions.SetColumnSpan(randomReferenceIdButton, 2);
            messageRow.Controls.Add(Caption("Mesaj"), 0, 0);
            messageRow.Controls.Add(publishMessage, 1, 0);
            messageRow.Controls.Add(messageActions, 2, 0);
            panel.Controls.Add(messageRow, 0, 2);
            return panel;
        }

        public void SetFontSizes(float logSize, float commandSize, float infoSize, float interfaceSize)
        {
            float nextScale = interfaceSize / 9F;
            if (connectionCollapsed) expandedConnectionHeight = (int)Math.Round(expandedConnectionHeight * nextScale / interfaceFontScale);
            interfaceFontScale = nextScale;
            updatePublishHeaderLayout();
            if (Math.Abs(publishFont.Size - commandSize) > .01F)
            {
                Font previous = publishFont;
                publishFont = new Font("Consolas", commandSize);
                publishMessage.Font = publishFont;
                previous.Dispose();
            }
            mqttLog.SetFontSizes(logSize, infoSize, interfaceSize);
        }

        public async Task ToggleConnectionAsync()
        {
            if (session.IsActive) { await DisconnectAsync(); return; }
            if (transportBusy) return;
            transportBusy = true;
            UpdateState();
            try
            {
                MqttProfile profile = profiles.GetPersistentConnectionProfile();
                ProfileChanged();
                sessionHistory = history;
                sessionName = profile.Name;
                await session.StartAsync(profile);
            }
            catch (OperationCanceledException) { AppendLog("ERR", "", "MQTT bağlantısı iptal edildi veya zaman aşımına uğradı."); }
            catch (Exception exception) { AppendLog("ERR", "", exception.Message); }
            finally { transportBusy = false; UpdateState(); }
        }

        public async Task DisconnectAsync()
        { await session.StopAsync(); AppendLog("SYS", "", "MQTT bağlantısı kapatıldı."); UpdateState(); }

        private async Task RunOperation(Func<Task> operation)
        {
            try { await operation(); }
            catch (OperationCanceledException) { AppendLog("ERR", "", "İşlem iptal edildi."); }
            catch (Exception exception) { AppendLog("ERR", "", exception.Message); }
        }

        private void UpdateState()
        {
            if (IsDisposed) return;
            UpdateLogCaption();
            UpdateConnectionPanel(IsConnected);
            profiles.SetSessionActive(IsActive);
            subscribeButton.Enabled = IsConnected;
            sendButton.Enabled = IsConnected;
            sendButton.BackColor = IsConnected ? Color.FromArgb(32, 111, 214) :
                (darkMode ? Color.FromArgb(72, 72, 72) : Color.FromArgb(224, 224, 224));
            string selected = subscribedTopics.SelectedItem as string;
            subscribedTopics.BeginUpdate();
            subscribedTopics.Items.Clear();
            subscribedTopics.Items.AddRange(session.IsActive ? session.Subscriptions : profiles.GetSelectedSubscriptions());
            if (selected != null) subscribedTopics.SelectedItem = selected;
            subscribedTopics.EndUpdate();
            unsubscribeButton.Enabled = IsConnected && subscribedTopics.SelectedIndex >= 0;
            Action handler = StateChanged;
            if (handler != null) handler();
        }

        private bool ValidatePublishJson()
        {
            if (publishMessage.ValidateJson()) return true;
            AppendLog("ERR", "", "JSON: " + publishMessage.ValidationError.Message + " (satır " +
                publishMessage.ValidationError.Line + ", sütun " + publishMessage.ValidationError.Column + ")");
            return false;
        }

        private void FormatPublishJson(bool beautify)
        {
            if (!ValidatePublishJson()) return;
            string formatted = beautify ? JsonTextFormatter.Beautify(publishMessage.Text) : JsonTextFormatter.Compress(publishMessage.Text);
            if (formatted != publishMessage.Text)
            {
                // Replace as an edit so Ctrl+Z can restore the original formatting.
                publishMessage.ReplaceAllWithUndo(formatted);
            }
            publishMessage.Focus();
        }

        private async Task PublishAsync()
        {
            if (!ValidatePublishJson()) return;
            sendButton.Enabled = false;
            await RunOperation(delegate { return session.PublishAsync(publishTopic.Text, publishMessage.Text); });
            UpdateState();
        }

        private void UpdateConnectionPanel(bool connected)
        {
            if (connected == connectionCollapsed) return;
            if (connected)
            {
                expandedConnectionHeight = connectionSplit.SplitterDistance;
            }
            connectionSplit.Panel1Collapsed = connected;
            int maximum = connectionSplit.Height - connectionSplit.SplitterWidth - connectionSplit.Panel2MinSize;
            if (!connected && maximum >= connectionSplit.Panel1MinSize)
                connectionSplit.SplitterDistance = Math.Max(connectionSplit.Panel1MinSize, Math.Min(expandedConnectionHeight, maximum));
            connectionCollapsed = connected;
        }

        private void AppendLog(string direction, string topic, string text)
        {
            if (IsDisposed || mqttLog.IsDisposed) return;
            mqttLog.AddEntry(direction, topic, System.Text.Encoding.UTF8.GetBytes(text ?? ""), 0, false);
        }

        private void Post(Action action)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            { try { BeginInvoke(new Action(delegate { if (!IsDisposed) action(); })); } catch (InvalidOperationException) { } }
            else action();
        }

        private void RefreshSavedMessages(string id)
        {
            refreshingMessages = true;
            savedMessages.Items.Clear();
            savedMessages.Items.Add("Yeni mesaj");
            int selected = 0;
            foreach (SavedMqttMessage message in messages)
            { int index = savedMessages.Items.Add(message); if (message.Id == id) selected = index; }
            savedMessages.SelectedIndex = selected;
            refreshingMessages = false;
            UpdateMessageButtons();
        }
        private void SelectSavedMessage()
        {
            if (refreshingMessages) return;
            SavedMqttMessage selected = savedMessages.SelectedItem as SavedMqttMessage;
            publishTopic.Text = selected == null ? "" : selected.Topic;
            publishMessage.Text = selected == null ? "" : selected.Message;
            UpdateMessageButtons();
        }
        private void UpdateMessageButtons()
        {
            bool selected = savedMessages.SelectedItem is SavedMqttMessage;
            saveMessageButton.Enabled = !messagesLoadFailed;
            updateMessageButton.Enabled = selected && !messagesLoadFailed;
            deleteMessageButton.Enabled = selected && !messagesLoadFailed;
        }

        private string AskMessageName()
        {
            using (Form dialog = new Form { Text = "Mesajı kaydet", Size = new Size(390, 156),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Font = Font })
            {
                Label label = new Label { Text = "Mesaj adı", Left = 14, Top = 12, AutoSize = true };
                TextBox name = new TextBox { Left = 14, Top = 34, Width = 342, AccessibleName = "Kaydedilecek mesaj adı" };
                Button ok = new Button { Text = "Kaydet", Left = 184, Top = 72, Width = 82 };
                Button cancel = new Button { Text = "İptal", Left = 274, Top = 72, Width = 82, DialogResult = DialogResult.Cancel };
                ok.Click += delegate { if (name.Text.Trim().Length > 0) dialog.DialogResult = DialogResult.OK; else name.Focus(); };
                dialog.Controls.AddRange(new Control[] { label, name, ok, cancel });
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                ApplyColors(dialog, darkMode);
                return dialog.ShowDialog(FindForm()) == DialogResult.OK ? name.Text.Trim() : null;
            }
        }

        private void SaveNewMessage(string name)
        {
            if (messagesLoadFailed || string.IsNullOrWhiteSpace(name)) return;
            SavedMqttMessage message = new SavedMqttMessage { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(),
                CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow, Topic = publishTopic.Text, Message = publishMessage.Text };
            List<SavedMqttMessage> updated = new List<SavedMqttMessage>(messages);
            updated.Add(message);
            PersistMessages(updated, message.Id, "Mesaj kaydedildi: " + message.Name);
        }
        private void UpdateSavedMessage()
        {
            SavedMqttMessage selected = savedMessages.SelectedItem as SavedMqttMessage;
            if (selected == null || messagesLoadFailed) return;
            SavedMqttMessage updatedMessage = selected.Copy();
            updatedMessage.Topic = publishTopic.Text;
            updatedMessage.Message = publishMessage.Text;
            updatedMessage.UpdatedAtUtc = DateTime.UtcNow;
            List<SavedMqttMessage> updated = new List<SavedMqttMessage>(messages);
            updated[updated.FindIndex(delegate(SavedMqttMessage item) { return item.Id == selected.Id; })] = updatedMessage;
            PersistMessages(updated, selected.Id, "Mesaj güncellendi: " + selected.Name);
        }
        private void DeleteSavedMessage()
        {
            SavedMqttMessage selected = savedMessages.SelectedItem as SavedMqttMessage;
            if (selected == null || messagesLoadFailed) return;
            List<SavedMqttMessage> updated = new List<SavedMqttMessage>(messages);
            updated.RemoveAll(delegate(SavedMqttMessage item) { return item.Id == selected.Id; });
            PersistMessages(updated, null, "Kayıt silindi: " + selected.Name);
        }
        private void PersistMessages(List<SavedMqttMessage> updated, string id, string notice)
        {
            try
            {
                SavedMqttMessageStore.Save(messagesPath, updated);
                messages = updated;
                RefreshSavedMessages(id);
                AppendLog("SYS", "", notice);
            }
            catch (Exception) { AppendLog("ERR", "", "Mesaj kayıtları kaydedilemedi. Mevcut kayıtlar korundu."); }
        }

        public void ApplyTheme(bool dark)
        {
            darkMode = dark;
            ApplyColors(this, dark);
            profiles.ApplyTheme(dark);
            sendButton.BackColor = IsConnected ? Color.FromArgb(32, 111, 214) :
                (darkMode ? Color.FromArgb(72, 72, 72) : Color.FromArgb(224, 224, 224));
            sendButton.ForeColor = Color.White;
        }
        private static void ApplyColors(Control control, bool dark)
        {
            MqttLogControl log = control as MqttLogControl;
            if (log != null) { log.ApplyTheme(dark); return; }
            Color surface = dark ? Color.FromArgb(48, 48, 48) : Color.FromArgb(240, 240, 240);
            Color input = dark ? Color.FromArgb(63, 63, 63) : Color.White;
            control.BackColor = control is TextBoxBase || control is ComboBox || control is ListBox ? input : surface;
            control.ForeColor = dark ? Color.FromArgb(224, 224, 224) : Color.FromArgb(40, 40, 40);
            if (control is SplitContainer) control.BackColor = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(200, 200, 200);
            foreach (Control child in control.Controls) ApplyColors(child, dark);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                profiles.ProfileChanged -= ProfileChanged;
                session.Dispose();
                if (filterErrors != null) filterErrors.Dispose();
                if (ignoreRuleHoverTimer != null) { ignoreRuleHoverTimer.Dispose(); ignoreRuleHoverTimer = null; }
                if (ignoreRuleToolTip != null) { ignoreRuleToolTip.Dispose(); ignoreRuleToolTip = null; }
            }
            base.Dispose(disposing);
            if (disposing && publishFont != null) { publishFont.Dispose(); publishFont = null; }
        }
    }
}
