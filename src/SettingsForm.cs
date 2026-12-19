using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ScreenTranslator
{
    // Окно настроек: способ запуска, язык распознавания, сервис перевода, поведение окна результата.
    internal sealed class SettingsForm : Form
    {
        private readonly Settings _settings;
        private readonly ToolTip _tips;

        private RadioButton _rbHold;
        private RadioButton _rbHotkey;
        private ComboBox _holdKeyBox;
        private HotkeyBox _hotkeyBox;
        private Label _holdHint;
        private ComboBox _ocrBox;
        private LinkLabel _installLangs;
        private Label _ocrHint;
        private ComboBox _targetBox;
        private ComboBox _providerBox;
        private Label _apiKeyLabel;
        private TextBox _apiKeyBox;
        private Label _apiUrlLabel;
        private TextBox _apiUrlBox;
        private Label _apiModelLabel;
        private TextBox _apiModelBox;
        private FlatButton _testBtn;
        private Label _testResult;
        private CheckBox _autoTranslate;
        private CheckBox _autoCopy;
        private CheckBox _autostart;
        private FlatButton _save;
        private FlatButton _cancel;

        public SettingsForm(Settings current)
        {
            _settings = current.Clone();
            Text = "Настройки — Экранный переводчик";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.75f);
            AutoScroll = true;
            _tips = new ToolTip();
            try { Icon = Icon.ExtractAssociatedIcon(Settings.ExePath); } catch { }

            int width = 620;
            int y = 14;
            y = BuildLaunchGroup(width, y);
            y = BuildOcrGroup(width, y);
            y = BuildTranslateGroup(width, y);
            y = BuildWindowGroup(width, y);
            y = BuildSystemGroup(width, y);

            _save = new FlatButton { Text = "Сохранить", Accent = true, Font = Theme.UiBold(9.5f), Size = new Size(130, 32) };
            _save.Click += delegate { if (ValidateSettings()) { Apply(); DialogResult = DialogResult.OK; } };
            _cancel = new FlatButton { Text = "Отмена", Font = Theme.Ui(9.5f), Size = new Size(100, 32) };
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            _cancel.SetBounds(width - 16 - 100, y, 100, 32);
            _save.SetBounds(_cancel.Left - 8 - 130, y, 130, 32);
            y += 32 + 14;

            Controls.AddRange(new Control[] { _save, _cancel });
            int height = Math.Min(y, Screen.PrimaryScreen.WorkingArea.Height - 40);
            ClientSize = new Size(width, height);
            AutoScrollMinSize = new Size(0, y);

            LoadFrom(_settings);
        }

        public Settings Result
        {
            get { return _settings; }
        }

        // ---------- построение интерфейса ----------

        private GroupBox MakeGroup(string title, int width, int y, int height)
        {
            var box = new GroupBox
            {
                Text = " " + title + " ",
                ForeColor = Theme.Muted,
                BackColor = Theme.Bg,
                Font = Theme.UiBold(9f)
            };
            box.SetBounds(16, y, width - 32, height);
            Controls.Add(box);
            return box;
        }

        private static Label MakeLabel(string text)
        {
            return new Label { Text = text, ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        }

        private static Label MakeNote(string text)
        {
            return new Label { Text = text, ForeColor = Theme.Muted, BackColor = Theme.Bg, AutoSize = false };
        }

        private static ComboBox MakeCombo()
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.BoxBg, ForeColor = Theme.Text, Font = Theme.Ui(9.75f) };
            return box;
        }

        private static TextBox MakeText()
        {
            return new TextBox { BackColor = Theme.BoxBg, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Ui(9.75f) };
        }

        private static CheckBox MakeCheck(string text)
        {
            return new CheckBox { Text = text, ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = true };
        }

        private int BuildLaunchGroup(int width, int y)
        {
            GroupBox g = MakeGroup("Запуск", width, y, 154);
            _rbHold = new RadioButton { Text = "Зажать клавишу и выделить область мышью:", ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = false, Checked = true };
            _rbHold.SetBounds(16, 28, 290, 24);
            _holdKeyBox = MakeCombo();
            foreach (int vk in Settings.HoldKeyChoices) _holdKeyBox.Items.Add(Settings.HoldKeyName(vk));
            _holdKeyBox.SetBounds(314, 26, 200, 24);
            _rbHotkey = new RadioButton { Text = "Или нажать горячую клавишу, затем выделить:", ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = false };
            _rbHotkey.SetBounds(16, 62, 290, 24);
            _hotkeyBox = new HotkeyBox();
            _hotkeyBox.SetBounds(314, 58, 200, 26);
            _holdHint = MakeNote("Удерживайте клавишу и тяните мышью — появится рамка. Пока клавиша зажата, клики с ней перехватываются приложением. Короткое нажатие без выделения работает как обычно. Esc — отмена.");
            _holdHint.SetBounds(36, 92, width - 32 - 56, 52);
            g.Controls.AddRange(new Control[] { _rbHold, _holdKeyBox, _rbHotkey, _hotkeyBox, _holdHint });

            _rbHold.CheckedChanged += delegate { UpdateActivationState(); };
            return g.Bottom + 10;
        }

        private int BuildOcrGroup(int width, int y)
        {
            GroupBox g = MakeGroup("Распознавание текста (встроенный движок Windows, офлайн)", width, y, 104);
            Label sourceLabel = MakeLabel("Исходный язык:");
            sourceLabel.SetBounds(16, 30, 110, 24);
            _ocrBox = MakeCombo();
            _ocrBox.SetBounds(134, 26, 230, 24);
            _installLangs = new LinkLabel { Text = "Установить ещё языки…", LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, BackColor = Theme.Bg, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
            _installLangs.SetBounds(376, 28, 200, 24);
            _ocrHint = MakeNote("В режиме «Авто» язык определяется по алфавиту. Дополнительные языки ставятся в Параметрах Windows → Время и язык → Язык (достаточно базового набора).");
            _ocrHint.SetBounds(36, 62, width - 32 - 56, 34);
            g.Controls.AddRange(new Control[] { sourceLabel, _ocrBox, _installLangs, _ocrHint });
            _installLangs.LinkClicked += delegate { OpenWindowsLanguageSettings(); };
            return g.Bottom + 10;
        }

        private int BuildTranslateGroup(int width, int y)
        {
            GroupBox g = MakeGroup("Перевод", width, y, 236);
            Label targetLabel = MakeLabel("Переводить на:");
            targetLabel.SetBounds(16, 30, 110, 24);
            _targetBox = MakeCombo();
            _targetBox.SetBounds(134, 26, 250, 24);
            foreach (TargetLanguage lang in Languages.All) _targetBox.Items.Add(lang.Name);

            Label providerLabel = MakeLabel("Сервис:");
            providerLabel.SetBounds(16, 62, 110, 24);
            _providerBox = MakeCombo();
            _providerBox.SetBounds(134, 58, 380, 24);
            foreach (string name in Translator.ProviderNames) _providerBox.Items.Add(name);

            _apiKeyLabel = MakeLabel("Ключ API:");
            _apiKeyLabel.SetBounds(16, 96, 110, 24);
            _apiKeyBox = MakeText();
            _apiKeyBox.SetBounds(134, 92, 380, 24);
            _apiKeyBox.UseSystemPasswordChar = true;

            _apiUrlLabel = MakeLabel("Адрес API:");
            _apiUrlLabel.SetBounds(16, 128, 110, 24);
            _apiUrlBox = MakeText();
            _apiUrlBox.SetBounds(134, 124, 380, 24);

            _apiModelLabel = MakeLabel("Модель:");
            _apiModelLabel.SetBounds(16, 160, 110, 24);
            _apiModelBox = MakeText();
            _apiModelBox.SetBounds(134, 156, 200, 24);

            _testBtn = new FlatButton { Text = "Проверить", Font = Theme.Ui(9.5f), Size = new Size(110, 28) };
            _testBtn.SetBounds(16, 194, 110, 28);
            _testResult = MakeNote(string.Empty);
            _testResult.TextAlign = ContentAlignment.MiddleLeft;
            _testResult.SetBounds(134, 194, 380, 28);

            g.Controls.AddRange(new Control[]
            {
                targetLabel, _targetBox, providerLabel, _providerBox, _apiKeyLabel, _apiKeyBox,
                _apiUrlLabel, _apiUrlBox, _apiModelLabel, _apiModelBox, _testBtn, _testResult
            });
            _providerBox.SelectedIndexChanged += delegate { UpdateProviderFields(); };
            _testBtn.Click += delegate { RunTest(); };
            return g.Bottom + 10;
        }

        private int BuildWindowGroup(int width, int y)
        {
            GroupBox g = MakeGroup("Рамка с текстом", width, y, 70);
            _autoTranslate = MakeCheck("Переводить сразу после выделения");
            _autoTranslate.SetBounds(16, 30, 280, 24);
            _autoCopy = MakeCheck("Копировать перевод в буфер автоматически");
            _autoCopy.SetBounds(320, 30, 280, 24);
            g.Controls.AddRange(new Control[] { _autoTranslate, _autoCopy });
            return g.Bottom + 10;
        }

        private int BuildSystemGroup(int width, int y)
        {
            GroupBox g = MakeGroup("Система", width, y, 66);
            _autostart = MakeCheck("Запускать при входе в Windows");
            _autostart.SetBounds(16, 28, 280, 24);
            g.Controls.Add(_autostart);
            return g.Bottom + 10;
        }

        public static void OpenWindowsLanguageSettings()
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error("open language settings", ex);
            }
        }

        // ---------- данные ----------

        private void LoadFrom(Settings s)
        {
            _rbHold.Checked = s.Mode != Settings.ModeHotkey;
            _rbHotkey.Checked = s.Mode == Settings.ModeHotkey;
            int holdIndex = Array.IndexOf(Settings.HoldKeyChoices, s.HoldKey);
            _holdKeyBox.SelectedIndex = holdIndex >= 0 ? holdIndex : 0;
            _hotkeyBox.Modifiers = s.HotkeyModifiers;
            _hotkeyBox.Key = s.HotkeyKey;

            _ocrBox.BeginUpdate();
            _ocrBox.Items.Clear();
            _ocrBox.Items.Add("Авто (определять по алфавиту)");
            int selected = 0;
            foreach (string tag in OcrService.AvailableLanguages())
            {
                if (string.Equals(tag, s.SourceLanguage, StringComparison.OrdinalIgnoreCase)) selected = _ocrBox.Items.Count;
                _ocrBox.Items.Add(Settings.OcrLanguageName(tag) + "  (" + tag + ")");
            }
            _ocrBox.EndUpdate();
            _ocrBox.SelectedIndex = selected;
            _ocrBox.Tag = OcrService.AvailableLanguages();

            _targetBox.SelectedIndex = Math.Max(0, Array.FindIndex(Languages.All, l => l.Code == s.TargetLanguage));
            _providerBox.SelectedIndex = Math.Max(0, Array.IndexOf(Translator.ProviderKeys, s.Provider));
            _apiKeyBox.Text = s.ApiKey ?? string.Empty;
            _apiUrlBox.Text = s.ApiUrl ?? string.Empty;
            _apiModelBox.Text = s.ApiModel ?? string.Empty;

            _autoTranslate.Checked = s.AutoTranslate;
            _autoCopy.Checked = s.AutoCopy;
            _autostart.Checked = s.LaunchAtStartup;

            foreach (ComboBox box in new[] { _holdKeyBox, _ocrBox, _targetBox, _providerBox }) Theme.StyleComboBox(box);
            UpdateActivationState();
            UpdateProviderFields();
        }

        private void UpdateActivationState()
        {
            bool hold = _rbHold.Checked;
            _holdKeyBox.Enabled = hold;
            _hotkeyBox.Enabled = !hold;
        }

        private void UpdateProviderFields()
        {
            string provider = _providerBox.SelectedIndex >= 0 ? Translator.ProviderKeys[_providerBox.SelectedIndex] : Translator.ProviderAuto;
            bool key = provider == Translator.ProviderDeepL || provider == Translator.ProviderYandex || provider == Translator.ProviderOpenAi;
            bool url = provider == Translator.ProviderOpenAi;
            bool model = provider == Translator.ProviderOpenAi;
            _apiKeyLabel.Visible = _apiKeyBox.Visible = key;
            _apiUrlLabel.Visible = _apiUrlBox.Visible = url;
            _apiModelLabel.Visible = _apiModelBox.Visible = model;
            if (provider == Translator.ProviderDeepL) _apiKeyLabel.Text = "Ключ DeepL:";
            else if (provider == Translator.ProviderYandex) _apiKeyLabel.Text = "API-ключ Yandex:";
            else _apiKeyLabel.Text = "Ключ API:";
            _testResult.Text = string.Empty;
        }

        private void Apply()
        {
            _settings.Mode = _rbHotkey.Checked ? Settings.ModeHotkey : Settings.ModeHold;
            int holdIndex = _holdKeyBox.SelectedIndex;
            if (holdIndex >= 0) _settings.HoldKey = Settings.HoldKeyChoices[holdIndex];
            _settings.HotkeyModifiers = _hotkeyBox.Modifiers;
            _settings.HotkeyKey = _hotkeyBox.Key;
            if (_ocrBox.SelectedIndex > 0)
            {
                var tags = (string[])_ocrBox.Tag;
                _settings.SourceLanguage = tags[_ocrBox.SelectedIndex - 1];
            }
            else
            {
                _settings.SourceLanguage = "auto";
            }
            _settings.TargetLanguage = _targetBox.SelectedIndex >= 0 ? Languages.All[_targetBox.SelectedIndex].Code : "ru";
            _settings.Provider = _providerBox.SelectedIndex >= 0 ? Translator.ProviderKeys[_providerBox.SelectedIndex] : Translator.ProviderAuto;
            _settings.ApiKey = _apiKeyBox.Text.Trim();
            _settings.ApiUrl = _apiUrlBox.Text.Trim();
            _settings.ApiModel = _apiModelBox.Text.Trim();
            _settings.AutoTranslate = _autoTranslate.Checked;
            _settings.AutoCopy = _autoCopy.Checked;
            _settings.LaunchAtStartup = _autostart.Checked;
        }

        private bool ValidateSettings()
        {
            if (_rbHotkey.Checked && _hotkeyBox.Key == 0)
            {
                MessageBox.Show(this, "Задайте горячую клавишу или выберите запуск с зажатой клавишей.", "Настройки", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            string provider = _providerBox.SelectedIndex >= 0 ? Translator.ProviderKeys[_providerBox.SelectedIndex] : Translator.ProviderAuto;
            if ((provider == Translator.ProviderDeepL || provider == Translator.ProviderYandex) && _apiKeyBox.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Для этого сервиса нужен ключ API.", "Настройки", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (provider == Translator.ProviderOpenAi && _apiModelBox.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Укажите имя модели для LLM-перевода.", "Настройки", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            return true;
        }

        private async void RunTest()
        {
            Apply();
            Settings snapshot = _settings.Clone();
            _testBtn.Enabled = false;
            _testResult.ForeColor = Theme.Muted;
            _testResult.Text = "Проверяю…";
            var watch = Stopwatch.StartNew();
            try
            {
                TargetLanguage target = _targetBox.SelectedIndex >= 0 ? Languages.All[_targetBox.SelectedIndex] : Languages.Find("ru");
                TranslationResult result = await Translator.TranslateAsync("Hello! This is a test of the screen translator.", target, snapshot, CancellationToken.None);
                _testResult.ForeColor = Theme.Success;
                _testResult.Text = "OK, " + watch.ElapsedMilliseconds + " мс: " + Truncate(result.Text, 50);
            }
            catch (Exception ex)
            {
                _testResult.ForeColor = Theme.Error;
                _testResult.Text = "Ошибка: " + Truncate(ex.Message, 60);
            }
            finally
            {
                _testBtn.Enabled = true;
            }
        }

        private static string Truncate(string s, int max)
        {
            if (s == null) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}
