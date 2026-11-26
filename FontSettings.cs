using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CommStudio
{
    // Scale fixed layout dimensions together with UI text. Payload editors have independent sizes.
    internal sealed class InterfaceFontScaler : IDisposable
    {
        private readonly Control root;
        private readonly Dictionary<Control, Font> originals = new Dictionary<Control, Font>();
        private readonly List<Font> fonts = new List<Font>();
        private float scale = 1F;

        public InterfaceFontScaler(Control control)
        {
            root = control;
            Capture(control);
            control.Disposed += delegate { Dispose(); };
        }

        private void Capture(Control control)
        {
            if (control is MqttLogControl) return;
            ContainerControl container = control as ContainerControl;
            if (container != null) container.AutoScaleMode = AutoScaleMode.None;
            TableLayoutPanel table = control as TableLayoutPanel;
            if (table != null && table.ColumnCount == 1 && table.ColumnStyles.Count == 0)
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (!(control is TextBoxBase && control.Font.FontFamily.Name == "Consolas") && !originals.ContainsKey(control))
            {
                originals.Add(control, (Font)control.Font.Clone());
                control.Disposed += delegate
                {
                    Font original;
                    if (originals.TryGetValue(control, out original)) { originals.Remove(control); original.Dispose(); }
                };
            }
            if (control.ContextMenuStrip != null && !originals.ContainsKey(control.ContextMenuStrip)) Capture(control.ContextMenuStrip);
            foreach (Control child in control.Controls) Capture(child);
        }

        public void Apply(float size, bool keepWindowSize)
        {
            float next = size / 9F;
            if (Math.Abs(next - scale) < .001F) return;
            Rectangle bounds = root.Bounds;
            float change = next / scale;
            Dictionary<SplitContainer, int[]> splits = new Dictionary<SplitContainer, int[]>();
            foreach (Control control in originals.Keys)
            {
                SplitContainer split = control as SplitContainer;
                if (split != null)
                    splits.Add(split, new[] { (int)Math.Round((split.FixedPanel == FixedPanel.Panel2 ?
                        (split.Orientation == Orientation.Horizontal ? split.Panel2.Height : split.Panel2.Width) : split.SplitterDistance) * change),
                        (int)Math.Round(split.Panel1MinSize * change), (int)Math.Round(split.Panel2MinSize * change) });
                TabControl tabs = control as TabControl;
                if (tabs != null) tabs.ItemSize = new Size((int)Math.Round(tabs.ItemSize.Width * change), (int)Math.Round(tabs.ItemSize.Height * change));
            }
            root.SuspendLayout();
            try
            {
                root.Scale(new SizeF(change, change));
                ApplyFonts(root, next);
                scale = next;
                if (keepWindowSize) root.Bounds = bounds;
            }
            finally { root.ResumeLayout(true); }
            LayoutTree(root);
            foreach (KeyValuePair<SplitContainer, int[]> item in splits)
            {
                SplitContainer split = item.Key;
                int available = (split.Orientation == Orientation.Horizontal ? split.Height : split.Width) - split.SplitterWidth;
                if (available < item.Value[1] + item.Value[2]) continue;
                split.Panel1MinSize = split.Panel2MinSize = 0;
                split.Panel1MinSize = item.Value[1]; split.Panel2MinSize = item.Value[2];
                if (!split.Panel1Collapsed && !split.Panel2Collapsed)
                    split.SplitterDistance = Math.Max(split.Panel1MinSize, Math.Min(available - split.Panel2MinSize,
                        split.FixedPanel == FixedPanel.Panel2 ? available - item.Value[0] : item.Value[0]));
            }
            LayoutTree(root);
        }

        private static void LayoutTree(Control control)
        {
            control.PerformLayout();
            foreach (Control child in control.Controls) LayoutTree(child);
        }

        public void Add(Control control)
        {
            Capture(control);
            control.Scale(new SizeF(scale, scale));
            ApplyFonts(control, scale);
        }

        private void ApplyFonts(Control control, float factor)
        {
            if (control is MqttLogControl) return;
            Font original;
            if (originals.TryGetValue(control, out original))
            {
                float size = original.Size * factor;
                Font font = fonts.Find(delegate(Font existing) { return existing.FontFamily.Name == original.FontFamily.Name &&
                    existing.Style == original.Style && Math.Abs(existing.Size - size) < .001F; });
                if (font == null) { font = new Font(original.FontFamily, size, original.Style); fonts.Add(font); }
                control.Font = font;
            }
            if (control.ContextMenuStrip != null) ApplyFonts(control.ContextMenuStrip, factor);
            foreach (Control child in control.Controls) ApplyFonts(child, factor);
        }

        public void Dispose()
        {
            foreach (Font font in originals.Values) font.Dispose();
            originals.Clear();
            foreach (Font font in fonts) font.Dispose();
            fonts.Clear();
        }
    }

    internal sealed class FontSettingsForm : Form
    {
        private readonly NumericUpDown[] sizes = new NumericUpDown[4];
        private readonly Label[] previews = new Label[4];
        private readonly Font[] previewFonts = new Font[4];
        private readonly List<AppearanceProfile> profiles = new List<AppearanceProfile>();
        private ComboBox profileChoice, themeChoice;
        private TextBox profileName;
        private Button updateProfileButton, deleteProfileButton;
        private Label profileStatus;
        private bool loadingProfile;
        public float LogSize { get { return (float)sizes[0].Value; } }
        public float CommandSize { get { return (float)sizes[1].Value; } }
        public float InterfaceSize { get { return (float)sizes[2].Value; } }
        public float InfoSize { get { return (float)sizes[3].Value; } }
        public bool DarkMode { get { return themeChoice.SelectedIndex == 1; } }
        public List<AppearanceProfile> Profiles { get { return profiles.ConvertAll(p => p.Clone()); } }
        public string SelectedProfileName
        {
            get
            {
                AppearanceProfile selected = profileChoice.SelectedItem as AppearanceProfile;
                return selected != null && MatchesCurrent(selected) ? selected.Name : null;
            }
        }

        public FontSettingsForm(float log, float command, float ui, float info, bool dark)
            : this(log, command, ui, info, dark, AppearanceProfile.CreateDefaults()) { }

        public FontSettingsForm(float log, float command, float ui, float info, bool dark,
            List<AppearanceProfile> savedProfiles, string selectedProfileName = null)
        {
            if (savedProfiles != null) profiles.AddRange(savedProfiles.ConvertAll(p => p.Clone()));
            Name = "fontSettingsForm"; Text = "Yazı boyutları ve görünüm";
            Font = new Font("Segoe UI", 9F);
            ClientSize = new Size(680, 690); FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            BackColor = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(245, 247, 250);
            ForeColor = dark ? Color.Gainsboro : Color.FromArgb(40, 40, 40);
            Panel scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(20, 16, 20, 8),
                ColumnCount = 1, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
            layout.Controls.Add(BuildProfiles(dark), 0, 0);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.Controls.Add(new Label { Text = "Boyutlar punto (pt) cinsindedir. Örnekler seçiminizi gösterir.", Dock = DockStyle.Fill }, 0, 1);
            string[] titles = { "Log metni", "Komut ve Publish metni", "Arayüz yazıları", "MQTT kart bilgileri" };
            string[] details = { "TCP / Serial logları ve MQTT mesaj içerikleri", "TCP / Serial komutları ve MQTT Publish alanı",
                "Menüler, düğmeler, başlıklar, bağlantı alanları ve pencereler", "Topic, saat, boyut, QoS ve sistem bildirimleri" };
            string[] examples = { "RX  01 03 00 FF   {\"value\": 123}", "{\"function\": \"heartbeat\"}", "Bağlan   Filtrele   Bağlantı ayarları", "/response   14:32:05.120 · 356 B · QoS 0" };
            float[] values = { log, command, ui, info };
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
                TableLayoutPanel group = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = new Padding(0, 0, 0, 8) };
                group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                group.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
                group.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
                group.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
                group.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                group.Controls.Add(new Label { Text = titles[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
                sizes[i] = new NumericUpDown { Name = "fontSize" + i, Minimum = 7, Maximum = i == 2 ? 14 : 24,
                    DecimalPlaces = 1, Increment = .5M, Value = (decimal)values[i], Dock = DockStyle.Fill,
                    AccessibleName = titles[i] + " (pt)", BackColor = dark ? Color.FromArgb(63, 63, 63) : Color.White, ForeColor = ForeColor };
                group.Controls.Add(sizes[i], 1, 0);
                Label description = new Label { Text = details[i], Dock = DockStyle.Fill };
                group.Controls.Add(description, 0, 1); group.SetColumnSpan(description, 2);
                previews[i] = new Label { Text = examples[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                    AutoEllipsis = true, BackColor = dark ? Color.FromArgb(45, 45, 45) : Color.White, Padding = new Padding(8, 0, 8, 0) };
                group.Controls.Add(previews[i], 0, 2); group.SetColumnSpan(previews[i], 2);
                sizes[i].ValueChanged += delegate { UpdatePreview(index); UpdateProfileStatus(); };
                layout.Controls.Add(group, 0, i + 2);
            }
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56,
                Padding = new Padding(16, 6, 16, 6), FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            Button apply = new Button { Name = "applyFontsButton", Text = "Uygula", DialogResult = DialogResult.OK, Size = new Size(88, 32) };
            Button cancel = new Button { Text = "İptal", DialogResult = DialogResult.Cancel, Size = new Size(88, 32) };
            Button defaults = new Button { Name = "defaultFontsButton", Text = "Varsayılanlar", Size = new Size(118, 32) };
            foreach (Button button in new[] { apply, cancel, defaults })
            {
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                button.BackColor = dark ? Color.FromArgb(65, 65, 65) : Color.FromArgb(225, 230, 236);
                actions.Controls.Add(button);
            }
            defaults.Click += delegate { sizes[0].Value = 9.5M; sizes[1].Value = 10; sizes[2].Value = 9; sizes[3].Value = 9; };
            scroll.Controls.Add(layout); Controls.Add(scroll); Controls.Add(actions);
            AcceptButton = apply; CancelButton = cancel;
            new InterfaceFontScaler(this).Apply(ui, false);
            int addedHeight = 0;
            for (int i = 0; i < 4; i++)
            {
                TableLayoutPanel group = (TableLayoutPanel)previews[i].Parent;
                int minimum = (int)Math.Ceiling(group.RowStyles[0].Height + group.RowStyles[1].Height) + 48 + group.Margin.Vertical;
                if (layout.RowStyles[i + 2].Height < minimum)
                {
                    addedHeight += minimum - (int)layout.RowStyles[i + 2].Height;
                    layout.RowStyles[i + 2].Height = minimum;
                }
            }
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + addedHeight);
            for (int i = 0; i < 4; i++) UpdatePreview(i);
            RefreshProfiles(profiles.Find(p => p.Name == selectedProfileName && MatchesCurrent(p)) ??
                profiles.Find(p => MatchesCurrent(p)));
            ApplyPreviewTheme(this);
            // Keep Apply/Cancel visible even when the existing interface font is large.
            Shown += delegate
            {
                Rectangle area = Screen.FromControl(Owner ?? this).WorkingArea;
                Size = new Size(Math.Min(Width, area.Width - 32), Math.Min(Height, area.Height - 32));
                Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)),
                    Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
            };
        }

        private Control BuildProfiles(bool dark)
        {
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5,
                RowCount = 4, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            foreach (int height in new[] { 28, 32, 28, 28 }) header.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            header.Controls.Add(new Label { Text = "Profil", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            profileChoice = new ComboBox { Name = "appearanceProfile", Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "Görünüm profili" };
            header.Controls.Add(profileChoice, 1, 0); header.SetColumnSpan(profileChoice, 4);
            header.Controls.Add(new Label { Text = "Ad", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
            profileName = new TextBox { Name = "appearanceProfileName", Dock = DockStyle.Fill, MaxLength = 60, AccessibleName = "Profil adı" };
            header.Controls.Add(profileName, 1, 1);
            Button add = new Button { Name = "addAppearanceProfile", Text = "Yeni kaydet", Dock = DockStyle.Fill };
            updateProfileButton = new Button { Name = "updateAppearanceProfile", Text = "Güncelle", Dock = DockStyle.Fill };
            deleteProfileButton = new Button { Name = "deleteAppearanceProfile", Text = "Sil", Dock = DockStyle.Fill };
            header.Controls.Add(add, 2, 1); header.Controls.Add(updateProfileButton, 3, 1); header.Controls.Add(deleteProfileButton, 4, 1);
            header.Controls.Add(new Label { Text = "Tema", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 2);
            themeChoice = new ComboBox { Name = "appearanceTheme", Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "Tema" };
            themeChoice.Items.AddRange(new object[] { "Açık", "Koyu" }); themeChoice.SelectedIndex = dark ? 1 : 0;
            header.Controls.Add(themeChoice, 1, 2); header.SetColumnSpan(themeChoice, 4);
            profileStatus = new Label { Name = "appearanceProfileStatus", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            header.Controls.Add(profileStatus, 0, 3); header.SetColumnSpan(profileStatus, 5);
            profileChoice.SelectedIndexChanged += delegate
            {
                if (loadingProfile) return;
                AppearanceProfile selected = profileChoice.SelectedItem as AppearanceProfile;
                if (selected != null)
                {
                    loadingProfile = true;
                    try
                    {
                        sizes[0].Value = (decimal)selected.LogFontSize; sizes[1].Value = (decimal)selected.CommandFontSize;
                        sizes[2].Value = (decimal)selected.InterfaceFontSize; sizes[3].Value = (decimal)selected.MqttInfoFontSize;
                        themeChoice.SelectedIndex = selected.IsDarkMode ? 1 : 0;
                        profileName.Text = selected.Name;
                    }
                    finally { loadingProfile = false; }
                }
                else profileName.Text = "";
                UpdateProfileStatus();
            };
            themeChoice.SelectedIndexChanged += delegate { ApplyPreviewTheme(this); UpdateProfileStatus(); };
            profileName.TextChanged += delegate { UpdateProfileStatus(); };
            add.Click += delegate { SaveProfile(false); };
            updateProfileButton.Click += delegate { SaveProfile(true); };
            deleteProfileButton.Click += delegate
            {
                AppearanceProfile selected = profileChoice.SelectedItem as AppearanceProfile;
                if (selected == null) return;
                profiles.Remove(selected);
                RefreshProfiles(null); // Keep the current sizes/theme; Cancel can restore the deleted profile.
            };
            return header;
        }

        private bool MatchesCurrent(AppearanceProfile profile)
        {
            return Math.Abs(profile.LogFontSize - LogSize) < .01F && Math.Abs(profile.CommandFontSize - CommandSize) < .01F &&
                Math.Abs(profile.InterfaceFontSize - InterfaceSize) < .01F && Math.Abs(profile.MqttInfoFontSize - InfoSize) < .01F &&
                profile.IsDarkMode == DarkMode;
        }

        private void RefreshProfiles(AppearanceProfile selected)
        {
            loadingProfile = true;
            try
            {
                profileChoice.Items.Clear(); profileChoice.Items.Add("Özel / mevcut ayarlar");
                foreach (AppearanceProfile profile in profiles) profileChoice.Items.Add(profile);
                profileChoice.SelectedIndex = selected == null ? 0 : profiles.IndexOf(selected) + 1;
                profileName.Text = selected == null ? "" : selected.Name;
            }
            finally { loadingProfile = false; }
            UpdateProfileStatus();
        }

        private void SaveProfile(bool update)
        {
            AppearanceProfile selected = profileChoice.SelectedItem as AppearanceProfile;
            if (update && selected == null) return;
            string name = profileName.Text.Trim();
            if (name.Length == 0)
            { profileStatus.Text = "Lütfen profil için bir ad yazın."; profileName.Focus(); return; }
            if (profiles.Exists(p => (!update || p != selected) && String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            { profileStatus.Text = "Bu ad zaten kullanılıyor. Başka bir ad seçin veya Güncelle'yi kullanın."; profileName.Focus(); return; }
            AppearanceProfile profile = update ? selected : new AppearanceProfile();
            profile.Name = name; profile.LogFontSize = LogSize; profile.CommandFontSize = CommandSize;
            profile.InterfaceFontSize = InterfaceSize; profile.MqttInfoFontSize = InfoSize; profile.IsDarkMode = DarkMode;
            if (!update) profiles.Add(profile);
            RefreshProfiles(profile);
        }

        private void UpdateProfileStatus()
        {
            if (loadingProfile) return;
            AppearanceProfile selected = profileChoice.SelectedItem as AppearanceProfile;
            updateProfileButton.Enabled = deleteProfileButton.Enabled = selected != null;
            profileStatus.Text = selected != null && (!MatchesCurrent(selected) || profileName.Text.Trim() != selected.Name)
                ? "Profil değişti. Güncelle ile profile aktarın; Uygula ile saklayın."
                : "Uygula tüm değişiklikleri kaydeder; İptal değişiklikleri geri alır.";
        }

        private void ApplyPreviewTheme(Control control)
        {
            bool input = control is TextBoxBase || control is ComboBox || control is NumericUpDown;
            control.BackColor = DarkMode ? (input ? Color.FromArgb(63, 63, 63) : Color.FromArgb(32, 32, 32))
                : (input ? Color.White : Color.FromArgb(245, 247, 250));
            control.ForeColor = DarkMode ? Color.Gainsboro : Color.FromArgb(40, 40, 40);
            Button button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                button.BackColor = DarkMode ? Color.FromArgb(65, 65, 65) : Color.FromArgb(225, 230, 236);
            }
            if (Array.IndexOf(previews, control) >= 0)
                control.BackColor = DarkMode ? Color.FromArgb(45, 45, 45) : Color.White;
            foreach (Control child in control.Controls) ApplyPreviewTheme(child);
        }

        private void UpdatePreview(int index)
        {
            Font previous = previewFonts[index];
            previewFonts[index] = new Font(index < 2 ? "Consolas" : "Segoe UI", (float)sizes[index].Value);
            previews[index].Font = previewFonts[index];
            if (previous != null) previous.Dispose();
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) foreach (Font font in previewFonts) if (font != null) font.Dispose();
        }
    }

    internal sealed partial class MainForm
    {
        private InterfaceFontScaler interfaceFontScaler;

        private void ShowFontSettings()
        {
            using (FontSettingsForm dialog = new FontSettingsForm(logFontSize, settings.CommandFontSize,
                settings.InterfaceFontSize, settings.MqttInfoFontSize, isDarkMode, settings.AppearanceProfiles, settings.SelectedAppearanceProfile))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                settings.LogFontSize = dialog.LogSize; settings.CommandFontSize = dialog.CommandSize;
                settings.InterfaceFontSize = dialog.InterfaceSize; settings.MqttInfoFontSize = dialog.InfoSize;
                settings.AppearanceProfiles = dialog.Profiles;
                settings.SelectedAppearanceProfile = dialog.SelectedProfileName;
                ApplyFontSettings();
                SetDarkMode(dialog.DarkMode);
                SaveSettings();
            }
        }

        private void ApplyFontSettings()
        {
            if (interfaceFontScaler == null) interfaceFontScaler = new InterfaceFontScaler(this);
            interfaceFontScaler.Apply(settings.InterfaceFontSize, true);
            applicationMenu.Font = Font;
            SetLogFontSize(settings.LogFontSize);
            mqttWorkspace.SetFontSizes(logFontSize, settings.CommandFontSize, settings.MqttInfoFontSize, settings.InterfaceFontSize);
            foreach (CommandRowControl row in commandRows) row.SetEditorFontSize(settings.CommandFontSize, settings.InterfaceFontSize);
            UpdateConnectionUi();
            ResizeCommandRows();
        }

        private void ApplyDialogFonts(Form dialog)
        { new InterfaceFontScaler(dialog).Apply(settings.InterfaceFontSize, false); }
    }
}
