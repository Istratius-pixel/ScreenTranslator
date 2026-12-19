using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenTranslator
{
    internal enum CapState
    {
        Idle,
        Armed,     // запущено горячей клавишей или треем, ждём нажатия мыши
        Selecting  // пользователь тянет рамку (снимок экрана для оверлея может ещё готовиться)
    }

    // Скрытое окно: принимает WM_HOTKEY и сообщения от вторых копий процесса.
    internal sealed class MessageWindow : NativeWindow
    {
        public Action<int, IntPtr, IntPtr> MessageReceived;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (MessageReceived != null) MessageReceived(m.Msg, m.WParam, m.LParam);
        }
    }

    internal sealed class WindowOwner : IWin32Window
    {
        private readonly IntPtr _handle;
        public WindowOwner(IntPtr handle) { _handle = handle; }
        public IntPtr Handle { get { return _handle; } }
    }

    // Жизнь приложения: хуки ввода (в отдельном потоке), оверлей, окно результата, значок в трее.
    internal sealed class AppContext : ApplicationContext
    {
        private const int HotkeyId = 0x5154;
        // Если дольше этого времени нет событий клавиши удержания, считаем её отпущенной:
        // авто-повтор клавиши приходит не реже раза в секунду, так что состояние само восстановится,
        // даже если событие отпускания по какой-то причине потерялось.
        private const int HoldStateTimeout = 1500;
        private static readonly IntPtr ArrowCursor = new IntPtr(32512);

        private readonly Settings _settings;
        private readonly Control _ui;   // скрытый контрол UI-потока: через него поток хуков передаёт команды в UI
        private readonly MessageWindow _window;
        private NotifyIcon _tray;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miCapture;
        private ToolStripMenuItem _miAutostart;
        private readonly Native.HookProc _mouseProc;
        private readonly Native.HookProc _keyboardProc;
        private readonly uint _msgCapture;
        private readonly uint _msgSettings;
        private readonly uint _msgExit;
        private readonly uint _msgRegion;
        private IntPtr _hookMouse = IntPtr.Zero;
        private IntPtr _hookKeyboard = IntPtr.Zero;
        private Thread _hookThread;
        private volatile int _hookThreadId;
        private bool _hotkeyRegistered;
        private Icon _icon;

        // Состояние захвата. _state, _downPoint и _currentPoint читаются и в потоке хуков, и в UI — под _gate.
        private readonly object _gate = new object();
        private CapState _state = CapState.Idle;
        private Point _downPoint;
        private Point _currentPoint;

        // Только поток хуков: клавиша удержания, которую мы глотаем (Caps Lock, F-клавиши, Ё).
        private bool _holdDown;
        private bool _holdConsumed;
        private bool _holdSwallowed;
        private int _holdTick;

        // Только UI-поток.
        private SelectionForm _overlay;
        private System.Windows.Forms.Timer _selectionTimer;
        private LensForm _popup;
        private volatile bool _popupOpen;
        private Form _settingsForm;
        private int _translateVersion;

        public AppContext(string[] args)
        {
            _settings = Settings.Load();
            _mouseProc = MouseHook;
            _keyboardProc = KeyboardHook;
            _ui = new Control();
            IntPtr uiHandle = _ui.Handle;   // создать дескриптор заранее: BeginInvoke из потока хуков пойдёт на него

            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Log.Error("UI", e.Exception);
                CancelCapture();
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Log.Error("Unhandled", e.ExceptionObject as Exception ?? new Exception(Convert.ToString(e.ExceptionObject)));
            };

            _window = new MessageWindow();
            _window.MessageReceived += OnWindowMessage;
            _window.CreateHandle(new CreateParams { Caption = "ScreenTranslatorMessageWindow" });
            _msgCapture = Native.RegisterWindowMessage("ScreenTranslator.Capture");
            _msgSettings = Native.RegisterWindowMessage("ScreenTranslator.Settings");
            _msgExit = Native.RegisterWindowMessage("ScreenTranslator.Exit");
            _msgRegion = Native.RegisterWindowMessage("ScreenTranslator.Region");

            CreateTray();
            InstallHooks();
            RegisterHotkey();
            if (_settings.LaunchAtStartup) _settings.ApplyAutostart(); // обновить путь до exe

            if (!_settings.FirstRunDone)
            {
                _tray.BalloonTipTitle = "Экранный переводчик запущен";
                _tray.BalloonTipText = "Зажмите " + Settings.HoldKeyName(_settings.HoldKey) + " и выделите область мышью: внутри рамки появится текст — его можно перевести или скопировать. Настройки — правой кнопкой по значку.";
                _tray.ShowBalloonTip(9000);
                _settings.FirstRunDone = true;
                _settings.Save();
            }

            ScheduleUiTest(args);

            // Команды, с которыми приложение запустили впервые (без уже работающей копии).
            if (Array.IndexOf(args, "--capture") >= 0) StartArmed();
            else if (Array.IndexOf(args, "--settings") >= 0) PostToUi(delegate { ShowSettings(null); });
            // Настройки открываются уже после старта Application.Run: ShowDialog блокирует конструктор,
            // и команда --exit, пришедшая во время открытых настроек, осталась бы без цикла сообщений.

            // После старта сразу отдаём системе неиспользуемые страницы: в простое приложение должно занимать минимум памяти.
            // Второй раз — после того, как закроется приветственная подсказка в трее: она снова подгружает страницы.
            var trimTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            int trims = 0;
            trimTimer.Tick += delegate
            {
                trims++;
                if (trims >= 2) { trimTimer.Stop(); trimTimer.Dispose(); }
                else trimTimer.Interval = 12000;
                TrimMemory();
            };
            trimTimer.Start();
        }

        // ---------- окно сообщений / запуск ----------

        private void OnWindowMessage(int msg, IntPtr wParam, IntPtr lParam)
        {
            uint m = (uint)msg;
            if (m == _msgCapture || (msg == Native.WM_HOTKEY && wParam.ToInt64() == HotkeyId)) StartArmed();
            else if (m == _msgSettings) ShowSettings(null);
            else if (m == _msgExit) ExitApp();
            else if (m == _msgRegion) ScheduleUiTest(new[] { "--ui-test", DecodeRect(wParam, lParam) });
        }

        private static string DecodeRect(IntPtr wParam, IntPtr lParam)
        {
            long w = wParam.ToInt64(), l = lParam.ToInt64();
            return string.Format("{0},{1},{2},{3}", (short)(w >> 16), (short)(w & 0xFFFF), (short)(l >> 16), (short)(l & 0xFFFF));
        }

        // --ui-test x,y,w,h : показать оверлей с рамкой, затем окно результата (для проверки без мышки).
        private void ScheduleUiTest(string[] args)
        {
            int index = Array.IndexOf(args, "--ui-test");
            if (index < 0 || index + 1 >= args.Length) return;
            string[] parts = args[index + 1].Split(',');
            if (parts.Length != 4) return;
            int x, y, w, h;
            if (!int.TryParse(parts[0], out x) || !int.TryParse(parts[1], out y) ||
                !int.TryParse(parts[2], out w) || !int.TryParse(parts[3], out h)) return;
            var rect = new Rectangle(x, y, w, h);
            var end = new Point(rect.Right, rect.Bottom);

            var overlayTimer = new System.Windows.Forms.Timer { Interval = 700 };
            overlayTimer.Tick += delegate
            {
                overlayTimer.Stop();
                overlayTimer.Dispose();
                if (GetState() != CapState.Idle) return;
                Bitmap shot;
                try { shot = Capture.VirtualScreen(); }
                catch (Exception ex) { Log.Error("capture", ex); return; }
                ShowOverlay(shot, rect.Location, end);
                var finishTimer = new System.Windows.Forms.Timer { Interval = 2500 };
                finishTimer.Tick += delegate
                {
                    finishTimer.Stop();
                    finishTimer.Dispose();
                    FinishCapture(rect.Location, end);
                };
                finishTimer.Start();
            };
            overlayTimer.Start();
        }

        // ---------- значок в трее ----------

        private static Icon LoadIcon()
        {
            try
            {
                using (var stream = typeof(AppContext).Assembly.GetManifestResourceStream("app.ico"))
                {
                    if (stream != null) return new Icon(stream);
                }
            }
            catch (Exception ex)
            {
                Log.Error("icon", ex);
            }
            return SystemIcons.Application;
        }

        private void CreateTray()
        {
            _icon = LoadIcon();
            _menu = new ContextMenuStrip();

            _miCapture = new ToolStripMenuItem("Выделить область") { Font = Theme.UiBold(9.5f) };
            _miCapture.Click += delegate { StartArmed(); };

            ToolStripMenuItem miSettings = new ToolStripMenuItem("Настройки…");
            miSettings.Click += delegate { ShowSettings(null); };

            _miAutostart = new ToolStripMenuItem("Запускать с Windows") { CheckOnClick = true, Checked = _settings.LaunchAtStartup };
            _miAutostart.CheckedChanged += delegate
            {
                _settings.LaunchAtStartup = _miAutostart.Checked;
                _settings.ApplyAutostart();
                _settings.Save();
            };

            ToolStripMenuItem miExit = new ToolStripMenuItem("Выход");
            miExit.Click += delegate { ExitApp(); };

            _menu.Items.AddRange(new ToolStripItem[] { _miCapture, new ToolStripSeparator(), miSettings, _miAutostart, new ToolStripSeparator(), miExit });
            Theme.StyleMenu(_menu);

            _tray = new NotifyIcon { Icon = _icon, ContextMenuStrip = _menu, Visible = true };
            _tray.DoubleClick += delegate { StartArmed(); };
            _tray.BalloonTipClicked += delegate { ShowSettings(null); };
            UpdateTrayText();
        }

        private void UpdateTrayText()
        {
            string hint = _settings.ActivationDisplay;
            _tray.Text = "Экранный переводчик — " + hint;
            _miCapture.Text = "Выделить область   (" + hint + ")";
        }

        // ---------- хуки (поток хуков) ----------

        // Хуки живут в собственном потоке с циклом сообщений: тяжёлая работа UI-потока (снимок экрана, отрисовка,
        // окно рамки) не задерживает обработку ввода, события не теряются и клавиши не «залипают».
        private void InstallHooks()
        {
            _hookThread = new Thread(HookThreadMain);
            _hookThread.IsBackground = true;
            _hookThread.Name = "ScreenTranslator.Hooks";
            _hookThread.Start();
        }

        private void HookThreadMain()
        {
            _hookThreadId = (int)Native.GetCurrentThreadId();
            Native.MSG probe;   // создать очередь сообщений потока до установки хуков
            Native.PeekMessage(out probe, IntPtr.Zero, 0, 0, 0);

            IntPtr module = Marshal.GetHINSTANCE(typeof(AppContext).Module);
            _hookKeyboard = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0);
            _hookMouse = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, module, 0);
            if (_hookKeyboard == IntPtr.Zero || _hookMouse == IntPtr.Zero)
                Log.Error("install hooks", new Win32Exception(Marshal.GetLastWin32Error()));

            Native.MSG msg;
            while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }
            if (_hookMouse != IntPtr.Zero) Native.UnhookWindowsHookEx(_hookMouse);
            if (_hookKeyboard != IntPtr.Zero) Native.UnhookWindowsHookEx(_hookKeyboard);
            _hookMouse = IntPtr.Zero;
            _hookKeyboard = IntPtr.Zero;
        }

        // Команда из потока хуков в UI-поток. BeginInvoke у скрытого контрола потокобезопасен.
        private void PostToUi(Action action)
        {
            try
            {
                _ui.BeginInvoke((MethodInvoker)delegate { action(); });
            }
            catch (Exception ex)
            {
                Log.Error("post to UI", ex);
            }
        }

        private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode == Native.HC_ACTION)
            {
                var info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                var point = new Point(info.pt.X, info.pt.Y);
                try
                {
                    if (OnMouse((int)wParam.ToInt64(), point)) return (IntPtr)1;
                }
                catch (Exception ex)
                {
                    Log.Error("mouse hook", ex);
                    AbortFromHook();
                }
            }
            return Native.CallNextHookEx(_hookMouse, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode == Native.HC_ACTION)
            {
                var info = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                try
                {
                    if (OnKey((int)wParam.ToInt64(), info)) return (IntPtr)1;
                }
                catch (Exception ex)
                {
                    Log.Error("keyboard hook", ex);
                    AbortFromHook();
                }
            }
            return Native.CallNextHookEx(_hookKeyboard, nCode, wParam, lParam);
        }

        private void AbortFromHook()
        {
            bool active;
            lock (_gate)
            {
                active = _state != CapState.Idle;
                _state = CapState.Idle;
            }
            if (active) PostToUi(CancelCapture);
        }

        private bool OnMouse(int msg, Point point)
        {
            CapState state = GetState();
            switch (state)
            {
                case CapState.Idle:
                    if (msg == Native.WM_LBUTTONDOWN)
                    {
                        if (_settings.Mode == Settings.ModeHold && HoldKeyDownNow())
                        {
                            BeginHoldFromHook(point);
                            return true;
                        }
                        if (_popupOpen) PostToUi(delegate { ClosePopupOutside(point); });
                    }
                    return false;

                case CapState.Armed:
                    if (msg == Native.WM_LBUTTONDOWN)
                    {
                        lock (_gate)
                        {
                            _downPoint = point;
                            _currentPoint = point;
                            _state = CapState.Selecting;
                        }
                        PostToUi(delegate { BeginArmedSelection(point); });
                        return true;
                    }
                    if (msg == Native.WM_RBUTTONDOWN || msg == Native.WM_MBUTTONDOWN)
                    {
                        SetState(CapState.Idle);
                        PostToUi(CancelCapture);
                        return true;
                    }
                    return false;

                case CapState.Selecting:
                    return OnSelectingMouse(msg, point);

                default:
                    return false;
            }
        }

        private bool OnSelectingMouse(int msg, Point point)
        {
            switch (msg)
            {
                case Native.WM_MOUSEMOVE:
                    // Движения не глотаем: иначе курсор замирает в точке нажатия. Оверлей обновляется по таймеру в UI.
                    lock (_gate) _currentPoint = point;
                    return false;

                case Native.WM_LBUTTONUP:
                    {
                        Point down;
                        lock (_gate)
                        {
                            _currentPoint = point;
                            down = _downPoint;
                            _state = CapState.Idle;
                        }
                        PostToUi(delegate { FinishCapture(down, point); });
                        return true;
                    }

                case Native.WM_LBUTTONDOWN:
                    return true;

                case Native.WM_RBUTTONDOWN:
                case Native.WM_MBUTTONDOWN:
                case Native.WM_XBUTTONDOWN:
                    SetState(CapState.Idle);
                    PostToUi(CancelCapture);
                    return true;

                case Native.WM_RBUTTONUP:
                case Native.WM_MBUTTONUP:
                case Native.WM_XBUTTONUP:
                case Native.WM_MOUSEWHEEL:
                case Native.WM_MOUSEHWHEEL:
                    return true;

                default:
                    return false;
            }
        }

        private bool OnKey(int msg, Native.KBDLLHOOKSTRUCT info)
        {
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool injected = (info.flags & Native.LLKHF_INJECTED) != 0;

            // Клавиша удержания, которую нужно глотать (Caps Lock, F-клавиши, Ё): её нажатие не должно
            // срабатывать в других программах, пока мы ждём, будет ли выделение. Модификаторы (Shift, Ctrl, Alt)
            // не трогаем — они проходят в систему как обычно, а в момент клика их состояние проверяется
            // через GetAsyncKeyState, так что «залипнуть» им не даёт сама система.
            if (!injected && _settings.Mode == Settings.ModeHold && !_settings.HoldKeyIsModifier && info.vkCode == (uint)_settings.HoldKey)
            {
                if (down)
                {
                    if (!_holdDown || unchecked(Environment.TickCount - _holdTick) > HoldStateTimeout)
                    {
                        _holdDown = true;
                        _holdConsumed = false;
                    }
                    _holdSwallowed = true;
                    _holdTick = Environment.TickCount;
                    return true;
                }

                // Отпускание. Если нажатие до нас не дошло (например, keydown прошёл мимо хука) — пропускаем,
                // чтобы система сама сняла возможное «зажатое» состояние клавиши.
                if (!_holdDown && !_holdSwallowed) return false;
                bool wasDown = _holdDown;
                _holdDown = false;
                _holdSwallowed = false;
                _holdTick = Environment.TickCount;
                // Зажали и отпустили без выделения — возвращаем клавишу системе (Caps Lock и т.п. работают как обычно).
                if (wasDown && !_holdConsumed) Native.ReinjectKey((ushort)info.vkCode);
                _holdConsumed = false;
                return true;
            }

            if (down)
            {
                if (info.vkCode == (uint)Native.VK_ESCAPE)
                {
                    if (GetState() != CapState.Idle)
                    {
                        SetState(CapState.Idle);
                        PostToUi(CancelCapture);
                        return true;
                    }
                    if (_popupOpen)
                    {
                        PostToUi(ClosePopup);
                        return true;
                    }
                    return false;
                }
                if (_popupOpen && IsControlOnly())
                {
                    uint vk = info.vkCode;
                    if (vk == 0x43) { PostToUi(CopyPopupSelection); return true; }      // Ctrl+C — копировать выделенное (или весь текст)
                    if (vk == 0x41) { PostToUi(SelectAllPopup); return true; }         // Ctrl+A — выделить всё
                    if (vk == Native.VK_RETURN) { PostToUi(TogglePopupTranslate); return true; }   // Ctrl+Enter — перевести
                }
            }
            return false;
        }

        private static bool KeyDownAsync(int vk)
        {
            return (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private static bool IsControlOnly()
        {
            if (!KeyDownAsync(Native.VK_CONTROL) && !KeyDownAsync(Native.VK_LCONTROL) && !KeyDownAsync(Native.VK_RCONTROL)) return false;
            if (KeyDownAsync(Native.VK_SHIFT) || KeyDownAsync(Native.VK_LSHIFT) || KeyDownAsync(Native.VK_RSHIFT)) return false;
            if (KeyDownAsync(Native.VK_MENU) || KeyDownAsync(Native.VK_LMENU) || KeyDownAsync(Native.VK_RMENU)) return false;
            if (KeyDownAsync(Native.VK_LWIN) || KeyDownAsync(Native.VK_RWIN)) return false;
            return true;
        }

        // Клавиша удержания сейчас зажата?
        private bool HoldKeyDownNow()
        {
            if (_settings.Mode != Settings.ModeHold) return false;
            int vk = _settings.HoldKey;
            if (_settings.HoldKeyIsModifier)
            {
                // левая и правая клавиши равнозначны; модификаторы система видит всегда, поэтому спрашиваем её
                if (KeyDownAsync(vk)) return true;
                if (vk == Native.VK_LSHIFT && KeyDownAsync(Native.VK_RSHIFT)) return true;
                if (vk == Native.VK_LCONTROL && KeyDownAsync(Native.VK_RCONTROL)) return true;
                if (vk == Native.VK_LMENU && KeyDownAsync(Native.VK_RMENU)) return true;
                return false;
            }
            return _holdDown && unchecked(Environment.TickCount - _holdTick) <= HoldStateTimeout;
        }

        private void BeginHoldFromHook(Point point)
        {
            _holdConsumed = true;
            lock (_gate)
            {
                _downPoint = point;
                _currentPoint = point;
                _state = CapState.Selecting;
            }
            PostToUi(delegate { BeginHoldCapture(point); });
        }

        // ---------- состояние захвата ----------

        private CapState GetState()
        {
            lock (_gate) return _state;
        }

        private void SetState(CapState state)
        {
            lock (_gate) _state = state;
        }

        private bool TrySetArmed()
        {
            lock (_gate)
            {
                if (_state != CapState.Idle) return false;
                _state = CapState.Armed;
                return true;
            }
        }

        // ---------- сценарий «зажать + выделить» (UI-поток) ----------

        private void BeginHoldCapture(Point start)
        {
            if (_popup != null) _popup.Close();
            Bitmap shot;
            try
            {
                shot = Capture.VirtualScreen();
            }
            catch (Exception ex)
            {
                Log.Error("capture", ex);
                CancelCapture();
                return;
            }
            Point cur;
            lock (_gate) cur = _currentPoint;
            ShowOverlay(shot, start, cur);
            StartSelectionTimer();
        }

        private void BeginArmedSelection(Point start)
        {
            if (_overlay == null)
            {
                SetState(CapState.Idle);
                return;
            }
            _overlay.BeginSelection(start);
            Point cur;
            lock (_gate) cur = _currentPoint;
            _overlay.UpdateSelection(cur);
            StartSelectionTimer();
        }

        private void ShowOverlay(Bitmap shot, Point start, Point current)
        {
            if (_overlay != null)
            {
                _overlay.Hide();
                _overlay.Dispose();
                _overlay = null;
            }
            _overlay = new SelectionForm(shot, start, current);
            _overlay.Show();
            SetCrosshair();
        }

        // Оверлей перерисовывается по таймеру, а не в хуке: хуки не тормозят, а быстрые движения мыши
        // объединяются в один кадр.
        private void StartSelectionTimer()
        {
            if (_selectionTimer == null)
            {
                _selectionTimer = new System.Windows.Forms.Timer { Interval = 15 };
                _selectionTimer.Tick += delegate
                {
                    if (_overlay == null) return;
                    Point cur;
                    lock (_gate) cur = _currentPoint;
                    _overlay.UpdateSelection(cur);
                };
            }
            _selectionTimer.Start();
        }

        private void StopSelectionTimer()
        {
            if (_selectionTimer != null) _selectionTimer.Stop();
        }

        // ---------- сценарий «горячая клавиша / трей» ----------

        private void StartArmed()
        {
            if (!TrySetArmed()) return;
            if (_popup != null) _popup.Close();
            Bitmap shot;
            try
            {
                shot = Capture.VirtualScreen();
            }
            catch (Exception ex)
            {
                Log.Error("capture", ex);
                SetState(CapState.Idle);
                return;
            }
            ShowOverlay(shot, Point.Empty, Point.Empty);
        }

        // ---------- завершение ----------

        private void FinishCapture(Point down, Point cur)
        {
            StopSelectionTimer();
            var rect = new Rectangle(
                Math.Min(down.X, cur.X), Math.Min(down.Y, cur.Y),
                Math.Abs(cur.X - down.X), Math.Abs(cur.Y - down.Y));

            Bitmap crop = null, region = null;
            int scale = 1;
            Rectangle ocrRect = Rectangle.Empty;
            if (_overlay != null && rect.Width >= 6 && rect.Height >= 6)
            {
                crop = Capture.Crop(_overlay.Screenshot, rect);
                ocrRect = Capture.OcrRegion(rect);
                region = Capture.CropForOcr(_overlay.Screenshot, ocrRect, out scale);
            }
            ResetToIdle();
            if (region == null)
            {
                if (crop != null) crop.Dispose();
                return;
            }
            ShowResult(rect, ocrRect, crop, region, scale);
        }

        private void CancelCapture()
        {
            ResetToIdle();
        }

        private void ResetToIdle()
        {
            StopSelectionTimer();
            SetState(CapState.Idle);
            if (_overlay != null)
            {
                _overlay.Hide();
                _overlay.Dispose();
                _overlay = null;
            }
            Native.SetCursor(Native.LoadCursor(IntPtr.Zero, ArrowCursor));
        }

        private void SetCrosshair()
        {
            Native.SetCursor(Native.LoadCursor(IntPtr.Zero, Native.IDC_CROSS));
        }

        // ---------- действия с открытой рамкой (UI-поток) ----------

        private void ClosePopupOutside(Point point)
        {
            if (_popup != null && _popup.Visible && !_popup.ContainsScreenPoint(point))
            {
                Log.Write("Click outside the frame at " + point + " — closing");
                _popup.Close();
            }
        }

        private void ClosePopup()
        {
            if (_popup != null && _popup.Visible) { Log.Write("Esc — closing the frame"); _popup.Close(); }
        }

        private void CopyPopupSelection()
        {
            Log.Write("Copy requested");
            if (_popup != null && _popup.Visible) _popup.CopySelection();
        }

        private void SelectAllPopup()
        {
            Log.Write("Select all requested");
            if (_popup != null && _popup.Visible) _popup.SelectAll();
        }

        private void TogglePopupTranslate()
        {
            Log.Write("Translate/Original requested");
            if (_popup != null && _popup.Visible) _popup.ToggleTranslate();
        }

        // ---------- распознавание и перевод ----------

        private void ShowResult(Rectangle rect, Rectangle ocrRect, Bitmap crop, Bitmap region, int scale)
        {
            LensForm popup = new LensForm(_settings, crop, rect);
            popup.TranslateRequested += delegate(string text) { TranslateTextFire(popup, text); };
            popup.Closed += delegate
            {
                if (_popup == popup)
                {
                    _popup = null;
                    _popupOpen = false;
                }
                TrimMemory();
            };
            _popup = popup;
            _popupOpen = true;
            Log.Write("Frame shown at " + rect + ", size " + rect.Width + "x" + rect.Height);
            RecognizeAsync(region, new Rectangle(rect.X - ocrRect.X, rect.Y - ocrRect.Y, rect.Width, rect.Height), scale, popup);
        }

        private async void RecognizeAsync(Bitmap region, Rectangle keep, int scale, LensForm popup)
        {
            string language = _settings.SourceLanguage;
            try
            {
                OcrText text = await Task.Run(() => OcrService.RecognizeAsync(region, language, scale, keep));
                region.Dispose();
                if (popup != _popup) return;
                if (text == null)
                {
                    popup.SetNotFound();
                    return;
                }
                popup.SetRecognized(text);
                if (_settings.AutoTranslate) popup.RequestTranslate();
            }
            catch (Exception ex)
            {
                region.Dispose();
                Log.Error("recognize", ex);
                if (popup == _popup) popup.SetError(ex.Message);
            }
        }

        // Обработчики событий не могут ждать Task — запускаем без ожидания (ошибки гасятся внутри).
        private async void TranslateTextFire(LensForm popup, string text)
        {
            await TranslateText(popup, text);
        }

        private async Task TranslateText(LensForm popup, string text)
        {
            int version = ++_translateVersion;
            TargetLanguage target = Languages.Find(popup.TargetCode) ?? Languages.Find("ru");
            try
            {
                TranslationResult result = await Translator.TranslateAsync(text, target, _settings, CancellationToken.None);
                if (popup != _popup || version != _translateVersion) return;
                popup.SetTranslation(result.Text);
                if (_settings.AutoCopy) ClipboardHelper.SetText(result.Text);
            }
            catch (Exception ex)
            {
                if (popup == _popup && version == _translateVersion)
                {
                    Log.Error("translate", ex);
                    popup.SetError("Не удалось перевести: " + ex.Message);
                }
            }
        }

        private void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Native.SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
        }

        // ---------- настройки ----------

        public void ShowSettings(IWin32Window owner)
        {
            if (_settingsForm != null) return;   // окно уже открыто
            try
            {
                using (var form = new SettingsForm(_settings))
                {
                    _settingsForm = form;
                    form.StartPosition = FormStartPosition.CenterScreen;
                    if (form.ShowDialog(owner) == DialogResult.OK)
                    {
                        _settings.CopyFrom(form.Result);
                        _settings.Save();
                        RegisterHotkey();
                        _settings.ApplyAutostart();
                        UpdateTrayText();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("settings", ex);
            }
            finally
            {
                _settingsForm = null;
            }
        }

        private void RegisterHotkey()
        {
            if (_hotkeyRegistered)
            {
                Native.UnregisterHotKey(_window.Handle, HotkeyId);
                _hotkeyRegistered = false;
            }
            if (_settings.Mode != Settings.ModeHotkey) return;
            _hotkeyRegistered = Native.RegisterHotKey(_window.Handle, HotkeyId, _settings.HotkeyModifiers | Native.MOD_NOREPEAT, _settings.HotkeyKey);
            if (!_hotkeyRegistered) Log.Write("Не удалось зарегистрировать горячую клавишу " + Settings.HotkeyDisplay(_settings.HotkeyModifiers, _settings.HotkeyKey) + " — она занята другим приложением.");
        }

        private void ExitApp()
        {
            try
            {
                // модальное окно настроек само по себе не закрывается — не даст приложению завершиться
                if (_settingsForm != null) _settingsForm.Close();
                // Останавливаем поток хуков: он сам снимет хуки, выйдя из цикла сообщений.
                int tid = _hookThreadId;
                if (tid != 0)
                {
                    Native.PostThreadMessage((uint)tid, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                    if (_hookThread != null) _hookThread.Join(400);
                }
                if (_hookMouse != IntPtr.Zero) Native.UnhookWindowsHookEx(_hookMouse);
                if (_hookKeyboard != IntPtr.Zero) Native.UnhookWindowsHookEx(_hookKeyboard);
                _hookMouse = IntPtr.Zero;
                _hookKeyboard = IntPtr.Zero;
                if (_hotkeyRegistered) Native.UnregisterHotKey(_window.Handle, HotkeyId);
                if (_popup != null) _popup.Close();
                ResetToIdle();
                _tray.Visible = false;
                _tray.Dispose();
                _icon.Dispose();
                _window.DestroyHandle();
                _ui.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("exit", ex);
            }
            ExitThread();
        }
    }
}
