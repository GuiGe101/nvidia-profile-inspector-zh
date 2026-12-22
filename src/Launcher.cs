// ============================================================================
//  NVIDIA Profile Inspector 中文启动器 (ZhLauncher)
//  作用：加载原版 nvidiaProfileInspector.exe，在运行时把界面英文替换成中文。
//  原理：进程内反射调用原程序入口点，装上 WPF 可视化树遍历器 + 定时器，
//        用 zh-CN.txt 词典做精确匹配 / " - " 分段匹配 / 词片替换。
//  特点：不修改原始 exe，不联网，词典文件外部可改，删掉启动器即可回到纯英文。
//  编译：csc /target:winexe /platform:anycpu ...
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhLauncher
{
    // ------------------------------------------------------------------ 词典
    internal sealed class Dict
    {
        private readonly Dictionary<string, string> _exact =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _exactLower =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, string>> _phrases =
            new List<KeyValuePair<string, string>>();
        private readonly string _dir;

        public int ExactCount { get { return _exact.Count; } }
        public int PhraseCount { get { return _phrases.Count; } }

        public Dict(string dir) { _dir = dir; }

        public void LoadAll()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("zh-CN.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream s = asm.GetManifestResourceStream(names[i]))
                            if (s != null) LoadStream(s);
                        break;
                    }
                }
            }
            catch { }

            try
            {
                string ext = Path.Combine(_dir, "zh-CN.txt");
                if (File.Exists(ext))
                    using (FileStream fs = new FileStream(ext, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        LoadStream(fs);
            }
            catch { }

            _phrases.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return b.Key.Length.CompareTo(a.Key.Length);
            });
        }

        private void LoadStream(Stream s)
        {
            StreamReader rd;
            try { rd = new StreamReader(s, new UTF8Encoding(false), true); }
            catch { rd = new StreamReader(s, true); }
            using (rd)
            {
                bool phraseMode = false;
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.Length == 0) continue;
                    if (t[0] == '#' || t.StartsWith("//", StringComparison.Ordinal)) continue;
                    if (t.StartsWith("[", StringComparison.Ordinal))
                    {
                        phraseMode = t.IndexOf("phrase", StringComparison.OrdinalIgnoreCase) >= 0;
                        continue;
                    }
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = t.Substring(0, eq).Trim();
                    string v = t.Substring(eq + 1).Trim();
                    if (k.Length == 0) continue;
                    if (v.Length == 0) continue;
                    if (phraseMode)
                    {
                        bool dup = false;
                        for (int i = 0; i < _phrases.Count; i++)
                            if (_phrases[i].Key == k) { dup = true; break; }
                        if (!dup) _phrases.Add(new KeyValuePair<string, string>(k, v));
                    }
                    else
                    {
                        _exact[k] = v;
                        // 驱动常把取值写成全大写（DISABLED / OFF / APPLICATION-CONTROLLED），
                        // 存一份小写索引做大小写不敏感兜底。
                        string low = k.ToLowerInvariant();
                        if (!_exactLower.ContainsKey(low)) _exactLower[low] = v;
                    }
                }
            }
        }

        private bool TryExact(string key, out string value)
        {
            if (_exact.TryGetValue(key, out value)) return true;
            return _exactLower.TryGetValue(key.ToLowerInvariant(), out value);
        }

        private static bool IsAsciiLetterOrDigit(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        private static bool IsWordChar(char c)
        {
            return IsAsciiLetterOrDigit(c) || c == '_';
        }

        private static bool HasAsciiLetter(string s)
        {
            for (int i = 0; i < s.Length; i++) if (IsAsciiLetterOrDigit(s[i])) return true;
            return false;
        }

        // 明显不该翻译的内容：路径、URL、扩展名、尺寸、纯数字、纯符号
        private static bool LooksLikeData(string s)
        {
            if (!HasAsciiLetter(s)) return false;   // 没有字母 -> 交给下面直接跳过
            if (s.IndexOf('\\') >= 0) return true;                        // 路径
            if (s.IndexOf("://", StringComparison.Ordinal) >= 0) return true;
            if (s.IndexOf("pack://", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string low = s.ToLowerInvariant();
            if (low.EndsWith(".exe") || low.EndsWith(".nip") || low.EndsWith(".dll") ||
                low.EndsWith(".xml") || low.EndsWith(".txt") || low.EndsWith(".cmd") ||
                low.EndsWith(".msi") || low.EndsWith(".zip") || low.EndsWith(".log")) return true;
            return false;
        }

        // 译文里如果还残留 ≥3 个字母的英文单词，说明这句没被完整译掉，
        // 宁可整串保留原文，也不要出现“已禁用 - Disable all non-default HW WARs”这种缝合句。
        private static bool HasEnglishWord(string s)
        {
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (letter) { run++; if (run >= 3) return true; }
                else run = 0;
            }
            return false;
        }

        private static string TrimReturn(string original, string core)
        {
            int lead = 0;
            while (lead < original.Length && char.IsWhiteSpace(original[lead])) lead++;
            int tail = original.Length;
            while (tail > lead && char.IsWhiteSpace(original[tail - 1])) tail--;
            return original.Substring(0, lead) + core + original.Substring(tail);
        }

        public string Translate(string raw)
        {
            if (raw == null) return null;
            string s = raw.Trim();
            if (s.Length == 0) return raw;
            if (s.Length > 400) return raw;
            if (!HasAsciiLetter(s)) return raw;
            if (LooksLikeData(s)) return raw;

            // 0) “0x00000004 Off / 0x00000000 DISABLED - OFF” 这种“十六进制 + 取值名”：
            //    数字原样保留，只翻后面那截取值名。
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                int sp = s.IndexOf(' ');
                if (sp > 2)
                {
                    string head = s.Substring(0, sp);
                    string tail = s.Substring(sp + 1).Trim();
                    bool hexOk = true;
                    for (int i = 2; i < head.Length; i++)
                    {
                        char c = head[i];
                        bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                        if (!ok) { hexOk = false; break; }
                    }
                    if (hexOk && tail.Length > 0)
                    {
                        string tt = Translate(tail);
                        if (!string.Equals(tt, tail, StringComparison.Ordinal) && !HasEnglishWord(tt))
                            return head + " " + tt;
                    }
                }
            }

            // 1) 整串精确匹配
            string v;
            if (TryExact(s, out v)) return TrimReturn(raw, v);

            // 2) 按 " - " 分段，各段精确匹配
            if (s.IndexOf(" - ", StringComparison.Ordinal) > 0)
            {
                string[] parts = s.Split(new string[] { " - " }, StringSplitOptions.None);
                bool all = true;
                var outParts = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim();
                    string tv;
                    if (TryExact(p, out tv)) outParts[i] = tv;
                    else { all = false; break; }
                }
                if (all) return TrimReturn(raw, string.Join(" - ", outParts));
            }

            // 3) 词片替换（长词优先，词边界保护）
            //    只对“像设置名/短标签”的串做替换：带句号或过长的句子（多为英文说明）整句保留，
            //    否则会出现“半句中文半句英文”的乱结果。
            if (s.IndexOf('.') < 0 && s.Length <= 64)
            {
                string replaced = ReplacePhrases(s);
                if (!string.Equals(replaced, s, StringComparison.Ordinal))
                    return TrimReturn(raw, replaced);
            }

            return raw;
        }

        private string ReplacePhrases(string input)
        {
            string cur = input;
            for (int pi = 0; pi < _phrases.Count; pi++)
            {
                string from = _phrases[pi].Key;
                string to = _phrases[pi].Value;
                int idx = cur.IndexOf(from, StringComparison.Ordinal);
                while (idx >= 0)
                {
                    bool leftOk = idx == 0 || !IsWordChar(cur[idx - 1]);
                    int end = idx + from.Length;
                    bool rightOk = end >= cur.Length || !IsWordChar(cur[end]);
                    if (leftOk && rightOk)
                    {
                        cur = cur.Substring(0, idx) + to + cur.Substring(end);
                        idx = cur.IndexOf(from, idx + to.Length, StringComparison.Ordinal);
                    }
                    else
                    {
                        idx = cur.IndexOf(from, idx + 1, StringComparison.Ordinal);
                    }
                }
            }
            return cur;
        }
    }

    // -------------------------------------------------------------- 界面翻译
    internal sealed class UiTranslator
    {
        private readonly Dict _dict;
        private readonly List<Popup> _popups = new List<Popup>();
        private readonly Dictionary<Type, PropertyInfo> _placeholderProps = new Dictionary<Type, PropertyInfo>();
        private bool _busy;
        private int _passCount;

        public UiTranslator(Dict dict) { _dict = dict; }

        public void OnOpened(object sender, RoutedEventArgs e)
        {
            try
            {
                Popup popup = sender as Popup;
                if (popup != null)
                {
                    if (!_popups.Contains(popup)) _popups.Add(popup);
                    if (popup.Child != null) Walk(popup.Child);
                }
                FrameworkElement fe = sender as FrameworkElement;
                if (fe != null) Walk(fe);
            }
            catch { }
        }

        public void TranslateAll()
        {
            if (_busy) return;
            _busy = true;
            _passCount++;
            try
            {
                Application app = Application.Current;
                if (app == null) return;

                try
                {
                    WindowCollection wins = app.Windows;
                    for (int i = 0; i < wins.Count; i++)
                    {
                        Window w = wins[i];
                        if (w == null) continue;
                        string title = w.Title;
                        if (!string.IsNullOrEmpty(title))
                        {
                            string rt = _dict.Translate(title);
                            if (!string.Equals(rt, title, StringComparison.Ordinal)) w.Title = rt;
                        }
                        Walk(w);
                    }
                }
                catch { }

                for (int i = _popups.Count - 1; i >= 0; i--)
                {
                    Popup p = _popups[i];
                    if (p == null || !p.IsOpen) { _popups.RemoveAt(i); continue; }
                    try { if (p.Child != null) Walk(p.Child); } catch { }
                }

                // Popup / ContextMenu / ToolTip 各自挂在独立的 PresentationSource 上，
                // 不在 Application.Windows 里，必须单独扫。
                try
                {
                    foreach (PresentationSource src in PresentationSource.CurrentSources)
                    {
                        if (src == null) continue;
                        Visual root = null;
                        try { root = src.RootVisual; } catch { }
                        if (root != null) Walk(root);
                    }
                }
                catch { }
            }
            finally { _busy = false; }
        }

        private void Walk(DependencyObject o)
        {
            if (o == null) return;
            try { TranslateNode(o); } catch { }

            int n = 0;
            try { n = VisualTreeHelper.GetChildrenCount(o); } catch { n = 0; }
            for (int i = 0; i < n; i++)
            {
                DependencyObject c = null;
                try { c = VisualTreeHelper.GetChild(o, i); } catch { }
                if (c != null) Walk(c);
            }
        }

        private void SetText(TextBlock tb)
        {
            string t = tb.Text;
            if (string.IsNullOrEmpty(t)) return;
            string r = _dict.Translate(t);
            if (!string.Equals(r, t, StringComparison.Ordinal)) tb.Text = r;
        }

        private void TranslateNode(DependencyObject o)
        {
            TextBlock tb = o as TextBlock;
            if (tb != null) { SetText(tb); return; }

            Run run = o as Run;
            if (run != null)
            {
                string t = run.Text;
                if (!string.IsNullOrEmpty(t))
                {
                    string r = _dict.Translate(t);
                    if (!string.Equals(r, t, StringComparison.Ordinal)) run.Text = r;
                }
                return;
            }

            HeaderedContentControl hcc = o as HeaderedContentControl;
            if (hcc != null)
            {
                string h = hcc.Header as string;
                if (!string.IsNullOrEmpty(h))
                {
                    string r = _dict.Translate(h);
                    if (!string.Equals(r, h, StringComparison.Ordinal)) hcc.Header = r;
                }
                // 继续走 ContentControl 逻辑
            }

            HeaderedItemsControl hic = o as HeaderedItemsControl;
            if (hic != null && hcc == null)
            {
                string h = hic.Header as string;
                if (!string.IsNullOrEmpty(h))
                {
                    string r = _dict.Translate(h);
                    if (!string.Equals(r, h, StringComparison.Ordinal)) hic.Header = r;
                }
            }

            ContentControl cc = o as ContentControl;
            if (cc != null)
            {
                string c = cc.Content as string;
                if (!string.IsNullOrEmpty(c))
                {
                    string r = _dict.Translate(c);
                    if (!string.Equals(r, c, StringComparison.Ordinal)) cc.Content = r;
                }
            }

            FrameworkElement fe = o as FrameworkElement;
            if (fe != null)
            {
                try
                {
                    string tip = fe.ToolTip as string;
                    if (!string.IsNullOrEmpty(tip))
                    {
                        string r = _dict.Translate(tip);
                        if (!string.Equals(r, tip, StringComparison.Ordinal)) fe.ToolTip = r;
                    }
                }
                catch { }

                if (fe is TextBox || fe.GetType().Name.IndexOf("TextBox", StringComparison.Ordinal) >= 0)
                    TranslatePlaceholder(fe);
            }

            // 取值列是可编辑 ComboBox，显示文本存在 TextBox 里（不是 TextBlock），
            // 得单独处理：只在“它属于某个 ComboBox 且当前没焦点”时替换，避免动用户正在输入的内容。
            TextBox tb2 = o as TextBox;
            if (tb2 != null)
            {
                string t = tb2.Text;
                if (!string.IsNullOrEmpty(t) && !tb2.IsFocused && InComboBox(tb2))
                {
                    string r = _dict.Translate(t);
                    if (!string.Equals(r, t, StringComparison.Ordinal))
                    {
                        try { tb2.Text = r; } catch { }
                    }
                }
            }
        }

        private static bool InComboBox(DependencyObject node)
        {
            DependencyObject cur = node;
            for (int i = 0; i < 8 && cur != null; i++)
            {
                if (cur is ComboBox) return true;
                try { cur = VisualTreeHelper.GetParent(cur); } catch { return false; }
            }
            return false;
        }

        private void TranslatePlaceholder(FrameworkElement fe)
        {
            Type t = fe.GetType();
            PropertyInfo pi;
            if (!_placeholderProps.TryGetValue(t, out pi))
            {
                pi = null;
                string[] names = { "PlaceholderText", "Placeholder", "WatermarkText", "Watermark", "EmptyTextContent", "EmptyText" };
                for (int i = 0; i < names.Length; i++)
                {
                    PropertyInfo cand = t.GetProperty(names[i], BindingFlags.Public | BindingFlags.Instance);
                    if (cand != null && cand.PropertyType == typeof(string) && cand.CanRead && cand.CanWrite)
                    {
                        pi = cand;
                        break;
                    }
                }
                _placeholderProps[t] = pi;
            }
            if (pi == null) return;
            try
            {
                string v = pi.GetValue(fe, null) as string;
                if (string.IsNullOrEmpty(v)) return;
                string r = _dict.Translate(v);
                if (!string.Equals(r, v, StringComparison.Ordinal)) pi.SetValue(fe, r, null);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ 入口
    internal static class Program
    {
        private const string TargetFile = "nvidiaProfileInspector.exe";
        private static Dict _dict;
        private static UiTranslator _translator;

        [STAThread]
        private static int Main(string[] args)
        {
            string dir;
            try { dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
            catch { dir = Environment.CurrentDirectory; }
            if (string.IsNullOrEmpty(dir)) dir = Environment.CurrentDirectory;

            bool disabled = false;
            var pass = new List<string>();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--zh-off", StringComparison.OrdinalIgnoreCase)) disabled = true;
                    else pass.Add(args[i]);
                }
            }

            string target = Path.Combine(dir, TargetFile);
            if (!File.Exists(target))
            {
                MessageBox.Show(
                    "找不到 " + TargetFile + "。\n请把本启动器放在 NVIDIA Profile Inspector 的同一目录下。",
                    "中文启动器", MessageBoxButton.OK, MessageBoxImage.Error);
                return 2;
            }

            try { Directory.SetCurrentDirectory(dir); } catch { }

            string[] forward = pass.ToArray();

            // 必须在独立 AppDomain 里跑原程序：WPF 用「入口程序集」解析相对 pack URI
            // （ui/styles/icons.xaml 之类）。若在本进程直接反射调 Main，入口程序集是本启动器，
            // 原程序的 BAML 一加载就找不到。AppDomain.ExecuteAssembly 能把入口程序集恢复成原 exe。
            AppDomainSetup setup = new AppDomainSetup();
            setup.ApplicationBase = dir;
            string cfg = Path.Combine(dir, "NvidiaProfileInspectorZh.exe.config");
            if (!File.Exists(cfg)) cfg = Path.Combine(dir, "nvidiaProfileInspector.exe.config");
            if (File.Exists(cfg)) setup.ConfigurationFile = cfg;
            setup.ShadowCopyFiles = null;

            AppDomain child = null;
            try { child = AppDomain.CreateDomain("NPI-zh", null, setup); }
            catch (Exception ex)
            {
                LogError(dir, ex.ToString());
                MessageBox.Show("创建运行域失败：\n" + ex.Message, "中文启动器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return 3;
            }

            child.SetData("zh.dir", dir);
            child.SetData("zh.off", disabled ? "1" : "0");
            try { child.DoCallBack(new CrossAppDomainDelegate(BootChild)); }
            catch (Exception ex)
            {
                LogError(dir, "BootChild: " + ex);
            }

            try
            {
                return child.ExecuteAssembly(target, forward);
            }
            catch (Exception ex)
            {
                LogError(dir, ex.ToString());
                MessageBox.Show("原程序启动失败，详情已写入 zh-launcher-error.log：\n\n" + ex.Message,
                    "中文启动器", MessageBoxButton.OK, MessageBoxImage.Error);
                return 5;
            }
        }

        // 这个方法运行在子运行域里：装配词典 + 启动界面翻译线程
        private static void BootChild()
        {
            AppDomain dom = AppDomain.CurrentDomain;
            string dir = dom.GetData("zh.dir") as string;
            if (string.IsNullOrEmpty(dir)) dir = Environment.CurrentDirectory;
            bool off = "1".Equals(dom.GetData("zh.off"));
            if (off) return;

            try
            {
                _dict = new Dict(dir);
                _dict.LoadAll();
                _translator = new UiTranslator(_dict);
            }
            catch { return; }

            Thread watcher = new Thread(WatchUi);
            watcher.IsBackground = true;
            watcher.Name = "zh-watcher";
            watcher.Start();
        }

        private static void LogError(string dir, string text)
        {
            try
            {
                File.WriteAllText(Path.Combine(dir, "zh-launcher-error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + text + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        private static void WatchUi()
        {
            Application app = null;
            for (int i = 0; i < 1200; i++)
            {
                try { app = Application.Current; } catch { app = null; }
                if (app != null) break;
                Thread.Sleep(25);
            }
            if (app == null) return;

            Dispatcher dp;
            try { dp = app.Dispatcher; } catch { return; }
            if (dp == null) return;

            try
            {
                dp.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    try
                    {
                        // 任何元素被载入时翻一次：天然覆盖 Popup / ContextMenu / ToolTip 里的内容，
                        // 因为它们的子元素同样会触发 Loaded。
                        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                            new RoutedEventHandler(_translator.OnOpened));
                        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
                            new RoutedEventHandler(_translator.OnOpened));
                        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent,
                            new RoutedEventHandler(_translator.OnOpened));

                        DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background, dp);
                        timer.Interval = TimeSpan.FromMilliseconds(220);
                        timer.Tick += delegate { _translator.TranslateAll(); };
                        timer.Start();
                        _translator.TranslateAll();
                    }
                    catch { }
                }));
            }
            catch { }
        }
    }
}
