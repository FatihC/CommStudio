using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class FontSettingsTests
{
    private static Assembly app;
    [STAThread]
    private static int Main()
    {
        string directory = Path.GetFullPath("tests\\bin\\font-settings-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            app = Assembly.LoadFrom("dist\\CommStudio.exe");
            Type store = app.GetType("CommStudio.SettingsStore");
            store.GetField("SettingsDirectory", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, directory);
            store.GetField("SettingsPath", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, path);
            Directory.CreateDirectory(directory);
            foreach (string json in new[] { "{}", "{\"CommandFontSize\":0,\"InterfaceFontSize\":99,\"MqttInfoFontSize\":-1}" })
            {
                File.WriteAllText(path, json);
                object defaults = store.GetMethod("Load").Invoke(null, null);
                Assert(Size(defaults, "CommandFontSize") == 10 && Size(defaults, "InterfaceFontSize") == 9 && Size(defaults, "MqttInfoFontSize") == 9,
                    "old and invalid settings restore valid defaults");
                Assert(ProfileList(defaults).Count == 3, "old settings receive starter appearance profiles");
            }
            File.WriteAllText(path, "{\"AppearanceProfiles\":[null,{\"Name\":\"  Test  \",\"InterfaceFontSize\":99},{\"Name\":\"test\"},{\"Name\":\" \"}]}");
            object normalized = store.GetMethod("Load").Invoke(null, null);
            Assert(ProfileList(normalized).Count == 1 && Size(ProfileList(normalized)[0], "InterfaceFontSize") == 9,
                "invalid profile values are repaired and empty/duplicate names are removed");
            File.Delete(path);
            using (Form form = NewMain())
            {
                Show(form);
                object workspace = Field(form, "mqttWorkspace");
                TextBox publish = (TextBox)Field(workspace, "publishMessage");
                publish.Text = "{\"device\":\"test\"}";
                CheckDialog(form, false);
                Assert(Size(Field(form, "settings"), "CommandFontSize") == 10, "cancel does not change application settings");
                CheckDialog(form, true);
                CheckFonts(form, 18, 20, 14, 16);
                Assert(publish.Text == "{\"device\":\"test\"}", "font changes preserve unsent Publish content");
                Assert(File.Exists(path), "Apply persists all font settings immediately");
                foreach (int tab in new[] { 0, 1, 2 })
                {
                    ((TabControl)Field(form, "connectionTabs")).SelectedIndex = tab; Application.DoEvents();
                    Capture(form, "fonts-large-" + tab);
                    Button connect = (Button)Field(form, "connectButton");
                    Assert(connect.ClientSize.Height >= connect.Font.Height, "connection action fits enlarged text");
                    Assert(connect.RectangleToScreen(connect.ClientRectangle).Right <= form.RectangleToScreen(form.ClientRectangle).Right,
                        "connection action remains inside the window at largest UI size");
                }
                for (int i = 0; i < 3; i++)
                {
                    SetSizes(form, 9.5F, 10, 9, 9);
                    SetSizes(form, 18, 20, 14, 16);
                }
                Invoke(form, "AddCommandRow", null, false);
                CheckFonts(form, 18, 20, 14, 16);
                SetSizes(form, 9.5F, 10, 9, 9);
                ((TabControl)Field(form, "connectionTabs")).SelectedIndex = 0;
                Capture(form, "fonts-restored");
            }
            using (Form reopened = NewMain())
            {
                Show(reopened);
                CheckFonts(reopened, 18, 20, 14, 16);
                using (Form about = (Form)Activator.CreateInstance(app.GetType("CommStudio.AboutForm"), new object[] { true }))
                {
                    Invoke(reopened, "ApplyDialogFonts", about); Show(about); Capture(about, "fonts-about-large");
                }
            }
            foreach (float ui in new[] { 7F, 14F })
                using (Form dialog = (Form)Activator.CreateInstance(app.GetType("CommStudio.FontSettingsForm"), new object[] { 24F, 24F, ui, 24F, true }))
                {
                    Show(dialog); Capture(dialog, "fonts-dialog-" + ui);
                    ((Button)dialog.Controls.Find("defaultFontsButton", true)[0]).PerformClick();
                    Assert(((NumericUpDown)dialog.Controls.Find("fontSize0", true)[0]).Value == 9.5M, "defaults restore the original sizes");
                }
            CheckAppearanceProfiles(store, path);
            Console.WriteLine("Font settings tests passed: appearance profile create/update/delete, theme selection, validation, cancel/apply, persistence, previews and font resizing.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            foreach (string file in new[] { path, path + ".tmp" }) if (File.Exists(file)) File.Delete(file);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
    private static void CheckDialog(Form owner, bool apply)
    {
        WithDialog(owner, apply, delegate(Form dialog)
        {
            decimal[] values = { 18, 20, 14, 16 };
            for (int i = 0; i < 4; i++) ((NumericUpDown)dialog.Controls.Find("fontSize" + i, true)[0]).Value = values[i];
            Capture(dialog, apply ? "fonts-dialog" : "fonts-dialog-cancel");
        });
    }
    private static void WithDialog(Form owner, bool apply, Action<Form> edit)
    {
        Exception failure = null;
        using (Timer timer = new Timer { Interval = 100 })
        {
            timer.Tick += delegate
            {
                timer.Stop();
                Form dialog = null;
                foreach (Form form in Application.OpenForms) if (form.Name == "fontSettingsForm") { dialog = form; break; }
                try
                {
                    Assert(dialog != null && dialog.Owner == owner, "font menu opens an owned dialog");
                    edit(dialog);
                    if (apply) ((Button)dialog.Controls.Find("applyFontsButton", true)[0]).PerformClick();
                    else dialog.DialogResult = DialogResult.Cancel;
                }
                catch (Exception error) { failure = error; if (dialog != null) dialog.DialogResult = DialogResult.Cancel; }
            };
            timer.Start();
            ContextMenuStrip menu = (ContextMenuStrip)Field(owner, "applicationMenu");
            ((ToolStripMenuItem)menu.Items["fontSettingsMenuItem"]).PerformClick();
        }
        if (failure != null) throw failure;
    }
    private static IList ProfileList(object settings)
    { return (IList)settings.GetType().GetProperty("AppearanceProfiles").GetValue(settings, null); }
    private static T Find<T>(Form form, string name) where T : Control
    { return (T)form.Controls.Find(name, true)[0]; }
    private static void CheckAppearanceProfiles(Type store, string path)
    {
        using (Form owner = NewMain())
        {
            SetSizes(owner, 9.5F, 10, 9, 9); Invoke(owner, "SetDarkMode", false); Show(owner);
            string before = File.ReadAllText(path);
            WithDialog(owner, false, delegate(Form dialog)
            {
                ComboBox choice = Find<ComboBox>(dialog, "appearanceProfile");
                ComboBox theme = Find<ComboBox>(dialog, "appearanceTheme");
                TextBox name = Find<TextBox>(dialog, "appearanceProfileName");
                choice.SelectedIndex = choice.FindStringExact("Gece");
                Assert(theme.SelectedIndex == 1 && dialog.BackColor.GetBrightness() < .5F,
                    "selecting a profile restores and previews its theme");
                choice.SelectedIndex = choice.FindStringExact("Standart");
                Find<NumericUpDown>(dialog, "fontSize0").Value = 17;
                Find<Button>(dialog, "updateAppearanceProfile").PerformClick();
                Assert(Size(ProfileList(Field(owner, "settings"))[0], "LogFontSize") == 9.5F,
                    "updates operate on a copy until Apply");
                name.Text = "   ";
                Find<Button>(dialog, "addAppearanceProfile").PerformClick();
                Assert(choice.Items.Count == 4, "empty names are rejected");
                name.Text = "  standart  ";
                Find<Button>(dialog, "addAppearanceProfile").PerformClick();
                Assert(choice.Items.Count == 4, "duplicate names are rejected ignoring case and surrounding whitespace");
                name.Text = "Çalışma";
                Find<Button>(dialog, "addAppearanceProfile").PerformClick();
                Assert(choice.Items.Count == 5, "new named profile is created");
                Find<NumericUpDown>(dialog, "fontSize1").Value = 16;
                name.Text = "Çalışma güncel";
                Find<Button>(dialog, "updateAppearanceProfile").PerformClick();
                choice.SelectedIndex = choice.FindStringExact("Standart");
                choice.SelectedIndex = choice.FindStringExact("Çalışma güncel");
                Assert(Find<NumericUpDown>(dialog, "fontSize1").Value == 16 && choice.Items.Count == 5,
                    "update preserves identity while saving the name and sizes");
                Find<Button>(dialog, "deleteAppearanceProfile").PerformClick();
                Assert(choice.Items.Count == 4 && Find<NumericUpDown>(dialog, "fontSize1").Value == 16,
                    "deleting a profile preserves editor values");
                choice.SelectedIndex = choice.FindStringExact("Gece");
                Find<Button>(dialog, "deleteAppearanceProfile").PerformClick();
            });
            Assert(File.ReadAllText(path) == before && ProfileList(Field(owner, "settings")).Count == 3 &&
                Size(ProfileList(Field(owner, "settings"))[0], "LogFontSize") == 9.5F && !(bool)Field(owner, "isDarkMode"),
                "Cancel discards profile additions, edits, deletions and theme changes without saving");
            WithDialog(owner, true, delegate(Form dialog)
            {
                Find<ComboBox>(dialog, "appearanceProfile").SelectedIndex = 3;
                decimal[] sizes = { 12, 13, 11, 10 };
                for (int i = 0; i < 4; i++) Find<NumericUpDown>(dialog, "fontSize" + i).Value = sizes[i];
                Find<ComboBox>(dialog, "appearanceTheme").SelectedIndex = 1;
                Find<TextBox>(dialog, "appearanceProfileName").Text = "Sunum kopyası";
                Find<Button>(dialog, "addAppearanceProfile").PerformClick();
                Find<TextBox>(dialog, "appearanceProfileName").Text = "Sunum";
                Find<Button>(dialog, "addAppearanceProfile").PerformClick();
                Capture(dialog, "appearance-profile-dark");
            });
            CheckFonts(owner, 12, 13, 11, 10);
            Assert((bool)Field(owner, "isDarkMode"), "Apply changes the application theme together with fonts");
            object reloaded = store.GetMethod("Load").Invoke(null, null);
            Assert(ProfileList(reloaded).Count == 5 && ProfileList(reloaded)[4].ToString() == "Sunum" &&
                Size(ProfileList(reloaded)[4], "CommandFontSize") == 13, "named profiles persist to disk");
        }
        using (Form reopened = NewMain())
        {
            Show(reopened);
            CheckFonts(reopened, 12, 13, 11, 10);
            Assert((bool)Field(reopened, "isDarkMode"), "theme persists on restart");
            WithDialog(reopened, true, delegate(Form dialog)
            {
                ComboBox choice = Find<ComboBox>(dialog, "appearanceProfile");
                Assert(choice.Text == "Sunum", "reopening remembers the selected profile even when another has identical values");
                while (choice.Items.Count > 1)
                {
                    choice.SelectedIndex = 1;
                    Find<Button>(dialog, "deleteAppearanceProfile").PerformClick();
                }
                Assert(!Find<Button>(dialog, "updateAppearanceProfile").Enabled &&
                    !Find<Button>(dialog, "deleteAppearanceProfile").Enabled, "profile actions disable when no saved profile is selected");
            });
        }
        Assert(ProfileList(store.GetMethod("Load").Invoke(null, null)).Count == 0,
            "deleting all profiles stays empty after restarting instead of restoring defaults");
    }
    private static void CheckFonts(Form form, float log, float command, float ui, float info)
    {
        Assert(Math.Abs(form.Font.Size - ui) < .1F, "interface font applied");
        Assert(Math.Abs(((Control)Field(form, "logView")).Font.Size - log) < .1F, "TCP/serial log font applied");
        object workspace = Field(form, "mqttWorkspace");
        Control mqttLog = (Control)Field(workspace, "mqttLog");
        Assert(Math.Abs(((Font)Field(mqttLog, "payloadFont")).Size - log) < .1F && Math.Abs(mqttLog.Font.Size - info) < .1F,
            "MQTT payload and information sizes are independent");
        Assert(Math.Abs(((Control)Field(workspace, "publishMessage")).Font.Size - command) < .1F, "Publish editor font applied");
        foreach (object row in (IEnumerable)Field(form, "commandRows"))
            Assert(Math.Abs(((Control)Field(row, "commandTextBox")).Font.Size - command) < .1F, "all command editors follow font choice");
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes("{\"value\":123}");
        mqttLog.GetType().GetMethod("AddEntry", new[] { typeof(string), typeof(string), typeof(byte[]), typeof(int), typeof(bool) })
            .Invoke(mqttLog, new object[] { "RX", "/test", bytes, 0, false });
        ((TabControl)Field(form, "connectionTabs")).SelectedIndex = 2; Application.DoEvents();
        foreach (Control panel in mqttLog.Controls) foreach (Control editor in panel.Controls)
            if (editor is RichTextBox) Assert(Math.Abs(editor.Font.Size - log) < .1F, "new virtualized messages use the selected font");
    }
    private static void SetSizes(Form form, float log, float command, float ui, float info)
    {
        object settings = Field(form, "settings");
        string[] names = { "LogFontSize", "CommandFontSize", "InterfaceFontSize", "MqttInfoFontSize" };
        float[] values = { log, command, ui, info };
        for (int i = 0; i < 4; i++) settings.GetType().GetProperty(names[i]).SetValue(settings, values[i], null);
        Invoke(form, "ApplyFontSettings"); Application.DoEvents();
    }
    private static Form NewMain() { return (Form)Activator.CreateInstance(app.GetType("CommStudio.MainForm"), true); }
    private static void Show(Form form) { form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-3000, -3000); form.Show(); Application.DoEvents(); }
    private static void Capture(Form form, string name) { using (Bitmap image = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size)); image.Save("tests\\bin\\" + name + ".png"); } }
    private static float Size(object settings, string property) { return (float)settings.GetType().GetProperty(property).GetValue(settings, null); }
    private static object Field(object target, string name) { return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target); }
    private static object Invoke(object target, string method, params object[] values) { return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(target, values); }
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
