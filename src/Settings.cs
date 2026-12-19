using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace ScreenTranslator
{
    public sealed class Settings
    {
        public const string ModeHold = "hold";
        public const string ModeHotkey = "hotkey";

        public string Mode = ModeHold;
        public int HoldKey = Native.VK_LSHIFT;
        public uint HotkeyModifiers = Native.MOD_CONTROL | Native.MOD_ALT;
        public uint HotkeyKey = 0x54; // T
        public string SourceLanguage = "auto";
        public string TargetLanguage = "ru";
        public string Provider = "auto";
        public string ApiKey = string.Empty;
        public string ApiUrl = "https://api.openai.com/v1";
        public string ApiModel = "gpt-4o-mini";
        public bool AutoTranslate = false;
        public bool AutoCopy = false;
        public bool LaunchAtStartup = false;
        public bool FirstRunDone = false;

        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }

        // Копирует все настройки из другого экземпляра (объект уже раздаан окнам по ссылке).
        public void CopyFrom(Settings other)
        {
            foreach (FieldInfo field in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                field.SetValue(this, field.GetValue(other));
        }

        public static string AppDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenTranslator"); }
        }

        private static string FilePath
        {
            get { return Path.Combine(AppDir, "settings.json"); }
        }

        public static string ExePath
        {
            get { return System.Windows.Forms.Application.ExecutablePath; }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var root = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8)) as IDictionary<string, object>;
                if (root == null) return s;
                string mode = Json.Str(root, "Mode");
                s.Mode = mode == ModeHotkey ? ModeHotkey : ModeHold;
                s.HoldKey = (int)Json.Num(root, "HoldKey", s.HoldKey);
                s.HotkeyModifiers = (uint)Json.Num(root, "HotkeyModifiers", s.HotkeyModifiers);
                s.HotkeyKey = (uint)Json.Num(root, "HotkeyKey", s.HotkeyKey);
                s.SourceLanguage = Json.Str(root, "SourceLanguage") ?? s.SourceLanguage;
                s.TargetLanguage = Json.Str(root, "TargetLanguage") ?? s.TargetLanguage;
                s.Provider = Json.Str(root, "Provider") ?? s.Provider;
                s.ApiKey = Json.Str(root, "ApiKey") ?? s.ApiKey;
                s.ApiUrl = Json.Str(root, "ApiUrl") ?? s.ApiUrl;
                s.ApiModel = Json.Str(root, "ApiModel") ?? s.ApiModel;
                s.AutoTranslate = Json.Bool(root, "AutoTranslate", false);
                s.AutoCopy = Json.Bool(root, "AutoCopy", false);
                s.LaunchAtStartup = Json.Bool(root, "LaunchAtStartup", false);
                s.FirstRunDone = Json.Bool(root, "FirstRunDone", false);
            }
            catch (Exception ex)
            {
                Log.Error("Load settings", ex);
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppDir);
                var root = new Dictionary<string, object>
                {
                    { "Mode", Mode },
                    { "HoldKey", HoldKey },
                    { "HotkeyModifiers", HotkeyModifiers },
                    { "HotkeyKey", HotkeyKey },
                    { "SourceLanguage", SourceLanguage },
                    { "TargetLanguage", TargetLanguage },
                    { "Provider", Provider },
                    { "ApiKey", ApiKey },
                    { "ApiUrl", ApiUrl },
                    { "ApiModel", ApiModel },
                    { "AutoTranslate", AutoTranslate },
                    { "AutoCopy", AutoCopy },
                    { "LaunchAtStartup", LaunchAtStartup },
                    { "FirstRunDone", FirstRunDone }
                };
                File.WriteAllText(FilePath, Json.Stringify(root), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log.Error("Save settings", ex);
            }
        }

        // Автозапуск через HKCU\...\Run (без прав администратора).
        public void ApplyAutostart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (LaunchAtStartup) key.SetValue("ScreenTranslator", "\"" + ExePath + "\"", RegistryValueKind.String);
                    else key.DeleteValue("ScreenTranslator", false);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Autostart", ex);
            }
        }

        public static string HotkeyDisplay(uint mods, uint vk)
        {
            var sb = new StringBuilder();
            if ((mods & Native.MOD_CONTROL) != 0) sb.Append("Ctrl + ");
            if ((mods & Native.MOD_ALT) != 0) sb.Append("Alt + ");
            if ((mods & Native.MOD_SHIFT) != 0) sb.Append("Shift + ");
            if ((mods & Native.MOD_WIN) != 0) sb.Append("Win + ");
            sb.Append(((System.Windows.Forms.Keys)vk).ToString());
            return sb.ToString();
        }

        public string ActivationDisplay
        {
            get
            {
                if (Mode == ModeHotkey) return HotkeyDisplay(HotkeyModifiers, HotkeyKey);
                return HoldKeyName(HoldKey) + " + мышь";
            }
        }

        public static string HoldKeyName(int vk)
        {
            switch (vk)
            {
                case Native.VK_CAPITAL: return "Caps Lock";
                case Native.VK_LSHIFT: return "Shift";
                case Native.VK_LCONTROL: return "Ctrl";
                case Native.VK_LMENU: return "Alt";
                case 0x77: return "F8";
                case 0x78: return "F9";
                case 0x79: return "F10";
                case 0xC0: return "Ё / `";
                default: return ((System.Windows.Forms.Keys)vk).ToString();
            }
        }

        public static int[] HoldKeyChoices
        {
            get { return new[] { Native.VK_LSHIFT, Native.VK_LCONTROL, Native.VK_LMENU, 0x78, 0x77, 0x79, 0xC0, Native.VK_CAPITAL }; }
        }

        // Для модификаторов клавиши слева и справа равнозначны.
        public bool IsHoldKeyCode(uint vk)
        {
            if (vk == (uint)HoldKey) return true;
            if (HoldKey == Native.VK_LSHIFT && vk == Native.VK_RSHIFT) return true;
            if (HoldKey == Native.VK_LCONTROL && vk == Native.VK_RCONTROL) return true;
            if (HoldKey == Native.VK_LMENU && vk == Native.VK_RMENU) return true;
            return false;
        }

        public bool HoldKeyIsModifier
        {
            get
            {
                return HoldKey == Native.VK_LSHIFT || HoldKey == Native.VK_LCONTROL || HoldKey == Native.VK_LMENU;
            }
        }

        public static string OcrLanguageName(string tag)
        {
            try
            {
                string name = new CultureInfo(tag).DisplayName;
                if (name.Length > 0) name = char.ToUpper(name[0], CultureInfo.CurrentCulture) + name.Substring(1);
                return name;
            }
            catch
            {
                return tag;
            }
        }
    }
}
