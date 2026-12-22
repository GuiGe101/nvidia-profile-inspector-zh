# 原理与踩坑记录

这篇文章解释三件事：为什么不能直接改文件、启动器到底在做什么、说明文字为什么走数据层。所有结论都是从目标程序上实测出来的，不是推测。

---

## 0. 目标程序的规格（实测）

| 项 | 值 |
|---|---|
| 文件 | `nvidiaProfileInspector.exe`，1,043,456 字节 |
| 架构 | PE32 / MACHINE=i386 / 未置 `32BITREQUIRED` → AnyCPU，IL only |
| 运行时 | .NET Framework 4.8，**WPF**（资源全是 `*.baml`，不是 WinForms） |
| 清单资源 | 只有两个：`nvidiaProfileInspector.g.resources`、`nvidiaProfileInspector.CustomSettingNames.xml` |
| `g.resources` | 29 个条目，全是 baml：`ui/views/mainwindow.baml`、`ui/themes/darktheme.baml`… |
| 本地化 | **没有**。`Culture=neutral`，无 `zh-CN/` 卫星目录，无 `NeutralResourcesLanguage` |
| 代码里的语言开关 | 搜 `Language` / `Culture` / `English` → 0 命中 |

结论：它从来没有中文这一套，不是"有但没开"。改系统语言、改区域设置都不会动一个字。

---

## 1. 为什么不能直接改文件里的英文

界面文字编译进了 `.baml`（XAML 的二进制形式），每段字符串前面有**长度前缀**，而 UTF-8 里中文 3 字节/字、英文 1 字节：

```
"Apply Changes"  13 字节
"应用更改"        12 字节   ← 长度变了
```

长度一变，后面所有记录要挪位置、所有内部偏移要重算。能做，但等于自己写一个 BAML 序列化器，改错一个字节就是白屏。

也试过"省事路线"：反编译成 XAML 再重新编译。用 `ilspycmd 11.3` 反出 272 个 `.cs` + 28 个 `.xaml`，其中 `ui/styles/icons.baml` 直接失败（`Cannot find StaticResource @15748`）——第一步就断。

**所以只能在文字进入内存之后动手。**

---

## 2. 第一个硬坑：反射调 `Main` 会把资源搞丢

最直觉的做法是 `Assembly.LoadFrom` + `entry.Invoke`。第一版就这么写的，启动即崩：

```
System.Windows.Markup.XamlParseException
 ---> System.IO.IOException: 找不到资源"ui/styles/icons.xaml"
   在 nvidiaProfileInspector.App.Main()
```

原因：WPF 解析**相对 pack URI**（`ui/styles/icons.xaml`）时用的是 `Assembly.GetEntryAssembly()`。在启动器进程里，入口程序集是**启动器自己**，原程序的 BAML 当然找不到。

`Application.ResourceAssembly` 是 public 可写的（在 PowerShell 里确实能设成 `nvidiaProfileInspector`），但在启动器进程里设完仍然报同一个错——说明 WPF 内部还有一条按入口程序集算好的基准路径，跟它博弈不划算。

**解法**：把原程序放进独立 `AppDomain`，用 `ExecuteAssembly` 启动，入口程序集天然就是原 exe：

```csharp
var setup = new AppDomainSetup { ApplicationBase = dir, ConfigurationFile = cfg };
AppDomain child = AppDomain.CreateDomain("NPI-zh", null, setup);
child.DoCallBack(new CrossAppDomainDelegate(BootChild)); // 在子域里装词典、起扫描线程
return child.ExecuteAssembly(target, forward);
```

注意词典和翻译器必须**在子域里**构造：`Application` 是 per-AppDomain 静态，父域拿到的 `Application.Current` 永远是 null。

---

## 3. 第二个硬坑：弹出菜单不在 `Application.Windows` 里

主窗口翻完是中文了，点开「外观」菜单却全是英文：

```
THEME / Midnight / Dark / Slate / Clean White / DENSITY / Modern …
```

因为 WPF 的 `Popup`（以及 `ContextMenu`、`ToolTip`）是**独立的顶层窗口 + 独立的 PresentationSource**，不在任何 Window 的可视化树里。扫描要多一路：

```csharp
foreach (PresentationSource src in PresentationSource.CurrentSources)
{
    Visual root = src.RootVisual;   // 弹出层自己的根
    if (root != null) Walk(root);
}
```

---

## 4. 扫描策略

三个触发点，各管一段：

| 触发 | 作用 |
|---|---|
| `DispatcherTimer`（220 ms，`DispatcherPriority.Background`） | 兜底：虚拟化回收后重新生成的控件、异步加载的文字 |
| `Application.Windows` | 每个窗口的视觉树 + `Title` |
| `PresentationSource.CurrentSources` | Popup / ContextMenu / ToolTip |
| `EventManager.RegisterClassHandler(typeof(FrameworkElement), LoadedEvent)` | 打开即翻，减少英文闪现 |

改哪些属性：

```
TextBlock.Text
Run.Text
ContentControl.Content                    ← 按钮
HeaderedContentControl / HeaderedItemsControl.Header   ← 菜单项
FrameworkElement.ToolTip
Window.Title
自定义占位符（反射找 Placeholder/Watermark 之类的 string 属性，按类型缓存 PropertyInfo）
```

### 陷阱：可编辑 ComboBox 的文字在 TextBox 里

取值列是可编辑 ComboBox，显示文本存在内部 `TextBox`，不是 `TextBlock`。最初的遍历器只处理 `TextBlock`，所以「已禁用 / 关闭」这类取值一个都没翻出来。

补的规则很克制：**只改"属于 ComboBox 且当前没有焦点"的 TextBox**，不会动用户正在输入的内容（搜索框）。

---

## 5. 词典匹配：三级 + 两道护栏

1. **整串精确匹配**
2. **` - ` 分段匹配**（每段都命中才组合）：`Antialiasing - Compatibility (DX1x)` → `抗锯齿 - 兼容性 (DX1x)`
3. **短语替换**（长词优先、词边界保护）

### 护栏一：数据启发式

含 `\`、`://`、`.exe/.nip/.xml/.dll` 结尾、`0x` 前缀、无 ASCII 字母的串一律不碰 —— 保证 `Cyberpunk2077.exe`、文件路径原样保留。

### 护栏二：句子保护

含 `.` 或长度 > 64 的整句跳过短语替换，只走精确匹配。

### 一次翻车教训：单字替换会毁掉整个界面

第一版为了覆盖广，把 `Mode` / `Enable` / `Rate` / `Buffer` 这类单字也放进替换表，结果：

- `Max Frame Rate` → `Max Frame 率`
- `Buffer-flipping mode` → `缓冲-flipping mode`
- `Control Panel` → `控制 Panel`

**单字替换是汉化工具最容易毁一个界面的地方。**后来全部撤掉，只保留多词短语。

### 取值列的两种特殊情况

- 驱动常把取值写成全大写（`DISABLED` / `OFF`）→ 加小写索引做大小写不敏感兜底；
- `0x00000000 Disabled` 这种"十六进制 + 取值名"：数字保留，只翻后半截；
- 但若译文里还残留 ≥3 个字母的英文单词，**整串放弃**，宁可英文也不出「已禁用 - Disable all non-default HW WARs」这种缝合句。

---

## 6. 说明文字为什么走数据层

反编译出来取数链路是：

```csharp
// DrsSettingsMetaService.GetDescription
public string GetDescription(uint settingId)
{
    string text = "";
    // 1) CustomSettings（CustomSettingNames.xml）
    if (AllowMetaFromInactiveSources || EnabledSettingSources.Contains(SettingMetaSource.CustomSettings))
        text = ((CustomSettingMetaService)...).GetDescription(settingId) ?? "";
    // 2) ReferenceSettings（Reference.xml）
    string result = "";
    if (AllowMetaFromInactiveSources || EnabledSettingSources.Contains(SettingMetaSource.ReferenceSettings))
        result = ((CustomSettingMetaService)...).GetDescription(settingId) ?? "";
    if (string.IsNullOrEmpty(text)) return result;
    return text;
}
```

枚举里 `CustomSettings = 10` 排第一，所以目录里放了 `CustomSettingNames.xml` 就优先用它：

```csharp
// AppBootstrapper.LoadCustomSettings
string text = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) + "\\CustomSettingNames.xml";
if (File.Exists(text)) { IsExternalCustomSettings = true; return CustomSettingNames.FactoryLoadFromFile(text); }
return CreateDefaultCustomSettings();
```

而且解析失败会**静默回退**到内置默认，`FactoryLoadFromFile` 外面就是 `catch`。

这就是作者留的扩展口，不是我撬出来的后门。

### 一个附带的好处：占位符

说明里那句「会使用安装的最新全局版本 (v310.9.16) 覆盖 DLSS-FG」，版本号是运行时注入的：

```csharp
// DlssHelper.ReplaceDlssVersions
str.Replace("${DlssVersion}", GetSnippetLatestVersion("dlss"))    // 读 nvngx_config.txt
str.Replace("${DlssgVersion}", ...)
str.Replace("${DlssdVersion}", ...)
```

翻译时 `${DlssVersion}` / `${DlssgVersion}` / `${DlssdVersion}` 各保留 2 处（生成后已核对），所以换驱动、更新 DLSS 后版本号自动跟着变，不用改文件。

---

## 7. CSN 合并策略：什么能搬，什么绝对不能搬

数据来自两处：程序内嵌的默认 CSN（115 项）+ 目录里的 `Reference.xml`（812 项），合并后 926 项。

**能搬**：名称、说明、分组。

**绝对不能搬**：

| 字段 | 搬了会怎样 |
|---|---|
| `Hidden` | `IsSettingHidden` 只看 custom settings；搬进来会让 Reference 里标了隐藏的 209 项在界面上消失 |
| `OverrideDefault` | 改变默认值 → "恢复默认"行为变了 |
| `Min/MaxRequiredDriverVersion`、`FallbackType` | 影响取值解析与可用性判断 |
| 取值名（`SettingValues`） | Reference 里的取值名是"禁用 - 禁用 3DSMax shim 层"这种长描述，搬进来第二列会变特别长 |

所以合并规则是：以**内嵌 CSN 全字段照抄**为基准，只从 `Reference.xml` 补"名称/说明/分组"和"CSN 没覆盖到的设置项"。

### 名称：机翻要克制

试过整体机翻名称，产出：

```
BM 提供回收 Dx1x      ← "BM Offer Reclaim Dx1x"
开普勒应用 ALD 战争    ← "Kepler Apply ALD WAR"
英格莱激光瞄准器       ← "Ingame laser sight"
```

驱动内部标识机翻只会变音译垃圾。所以**名称只保留原文**，交给词典翻常用项（约 300 条），中英并存反而更好检索。

---

## 8. 翻译流水线

```
合并 → 收集唯一字符串（1956 条）→ 批量翻译（24 条/批，哨兵 @@ 分隔）→ 缓存到 JSON → 回填生成 XML
```

### 坑：哨兵换行污染

第一批上线后列表行高全炸，出现一堆空白行。原因：分段用的哨兵是 `\n@@@\n`，`split("@@@")` 之后每段首尾都带 `\n`，于是每个设置名都变成 `"\n名称\n"`。

修法：切分后 `strip()`，并且**读取时也 strip**（这样已翻好的缓存不用重跑）。

### 术语归一

翻完过一遍替换表：

```
垫片 / 匀场层 → Shim
立体声 → 立体
残疾人 → 禁用          ← MT 把 Disabled 翻成"残疾人"
升级和帧生成 → 放大和帧生成
```

---

## 9. 版本依赖

| 组件 | 依赖 | 上游新版后 |
|---|---|---|
| 启动器 | 文件名 `nvidiaProfileInspector.exe` + WPF + .NET Framework 4.x | 照常工作（**不校验版本号或哈希**） |
| `zh-CN.txt` | 屏幕上出现的英文串 | 匹配不上就保持英文，不崩 |
| `CustomSettingNames.xml` | 按 `HexSettingID` 匹配 | 能用，但会**遮蔽新版内置元数据**，需重跑生成器 |

第 3 条是唯一需要主动维护的，重跑方式见 README「上游出新版怎么办」。
