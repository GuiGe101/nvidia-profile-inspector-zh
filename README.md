# nvidia-profile-inspector-zh

给 **NVIDIA Profile Inspector** 做中文的方案：**不改二进制、能跟版本、可随时回退**。

- 适配版本：`v3.0.2.1`（WPF / .NET Framework 4.8）
- 上游项目：[Orbmu2k/nvidiaProfileInspector](https://github.com/Orbmu2k/nvidiaProfileInspector)（MIT）
- 本仓库**不包含**上游的可执行文件，请自行从上表下载

```
界面文字  →  启动器在运行时替换（原 exe 一个字节不动）
每项说明  →  程序原生的 CustomSettingNames.xml 覆盖（数据层汉化）
```

---

## 下载 / 发布包

不想自己编译的话，直接用 [Releases](https://github.com/GuiGe101/nvidia-profile-inspector-zh/releases) 里的 zip。

`nvidia-profile-inspector-zh-v1.0.0.zip`（约 96 KB）内含：

| 文件 | 放进安装目录后 |
|---|---|
| `NvidiaProfileInspectorZh.exe` | 同名（已内嵌原程序图标） |
| `NvidiaProfileInspectorZh.exe.config` | 同名 |
| `zh-CN.txt` | 同名 |
| `CustomSettingNames.xml` | 同名（中文说明数据） |
| `安装说明.txt` | 可留可删 |

> 发布包**不含**上游二进制。请自行下载 NVIDIA Profile Inspector `v3.0.2.1`，再把上面这些文件放进同一个目录。

---

## 为什么不是"一个汉化好的 exe"

市面上已有的汉化版基本是**改过二进制的 exe**：上游一发新版就作废，出问题也没法判断是程序本身还是汉化的锅。这个项目换了个思路：

| | 改 exe 的汉化版 | 本项目 |
|---|---|---|
| 原程序 | 被修改 | **零改动**（时间戳、哈希都是原样） |
| 上游更新 | 要等作者重做 | 覆盖新 exe 后界面中文照旧生效 |
| 回退 | 需备份原版 | 删三个文件即可 |
| 加词 | 要重新编译 | 改一行文本，重启 |
| 来源 | 网盘包，无法验证 | 全部本机可编译、可审计 |

代价也写在下面「已知限制」里，不藏。

---

## 快速开始

1. 从上游下载 `v3.0.2.1` 的 zip，解压到一个目录（下文记为 `安装目录`）；
2. 把这几样放进 `安装目录`：

   | 从本仓库取 | 放到安装目录后叫 |
   |---|---|
   | 编译出的 `NvidiaProfileInspectorZh.exe` | 同名 |
   | `data/zh-CN.txt` | `zh-CN.txt` |
   | `data/CustomSettingNames.zh.xml` | **`CustomSettingNames.xml`**（必须改名） |

3. 双击 `NvidiaProfileInspectorZh.exe`。

> 原来的 `nvidiaProfileInspector.exe` 保持原样，想用英文版直接双击它就行。

---

## 目录结构

```
src/Launcher.cs                运行时汉化启动器（WPF，.NET Framework 4.x）
data/zh-CN.txt                 界面词条词典（英文=中文，可自己加）
data/CustomSettingNames.zh.xml 中文元数据：926 项设置 / 806 条说明 / 2407 条取值
data/csn_cache.json            1956 条机器翻译缓存（重跑生成器时不用再翻）
tools/translate_csn.py         合并上游 CSN + Reference.xml 并翻译 → 中文 CSN
tools/Extract-Csn.ps1          从 exe 里导出内嵌的默认 CustomSettingNames.xml
tools/IconExtract.cs           从 PE 里完整导出图标组（16/32/48，不是只取 32）
tools/build-launcher.ps1       编译启动器（只用系统自带 csc.exe）
docs/HOW-IT-WORKS.md           原理与踩坑记录
docs/USAGE.md                  使用说明 / 卸载 / 常见问题
```

---

## 原理速览

**界面层**：启动器把原程序装进独立 `AppDomain` 启动（不这么做，WPF 会按"启动器是主程序"去找资源，一开机就 `找不到资源 ui/styles/icons.xaml`），然后每 220 ms 扫描界面上所有控件，按词典替换 `TextBlock.Text` / `Content` / `Header` / `ToolTip` / `Title`。弹出菜单、右键菜单、提示气泡各自挂在独立的 `PresentationSource` 上，需要单独扫一遍。

**说明层**：反编译确认过取数顺序是

```
说明文字 ← CustomSettingNames.xml（CustomSettings，优先级最高）
        ← Reference.xml        （补位）
```

所以把这两份数据合并翻译后放进目录，程序自己就渲染中文了——换行、搜索、滚动全部正常，`${DlssVersion}` 这类运行时占位符也保留着，换驱动后版本号自动跟着更新。

细节和踩过的坑都写在 [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md)。

---

## 上游出新版怎么办

界面层通常不用动（它认的是"屏幕上的文字"，不是版本号）。说明层需要按新版数据重生成一次，几分钟：

```powershell
# 1) 从新版 exe 里导出它内嵌的 CSN
powershell -ExecutionPolicy Bypass -File tools\Extract-Csn.ps1 `
    -Exe "安装目录\nvidiaProfileInspector.exe" -OutFile work\csn_embed.xml

# 2) 用新版的 Reference.xml + 刚导出的 CSN 重新生成中文数据
python tools\translate_csn.py `
    --csn work\csn_embed.xml `
    --reference "安装目录\Reference.xml" `
    --cache data\csn_cache.json `
    --out data\CustomSettingNames.zh.xml

# 3) 覆盖到安装目录（记得改名）
copy data\CustomSettingNames.zh.xml "安装目录\CustomSettingNames.xml"
```

`--cache` 复用已有译文，只翻新增的那些。

---

## 自己改

- **界面用词**：编辑 `data/zh-CN.txt`，一行 `英文=中文`，重启启动器生效。
- **某项说明**：改 `data/CustomSettingNames.zh.xml` 里对应的 `<Description>`。
- **图标**：`IconExtract.exe nvidiaProfileInspector.exe assets\app.ico`，再用 `build-launcher.ps1 -Icon assets\app.ico` 重编。（本仓库不自带上游图标，按 MIT 保留归属更清楚。）
- **只想临时用英文**：`NvidiaProfileInspectorZh.exe --zh-off`

---

## 已知限制

1. **说明是机器翻译**：通顺度够用，个别句子有翻译腔（例如"填充层的允许列表"）。术语做过归一（`垫片/匀场层 → Shim`、`立体声 → 立体`、`残疾人 → 禁用`），不满意可以直接改 XML。
2. **设置名保留英文**：驱动内部标识（`Rhwequalatscreen`、`Vsh2`）机翻只会变音译垃圾；而 NPI 的教程、论坛全用英文名。所以只给约 300 条常用项配了中文，**中英并存**更好用也更方便搜。
3. **极短的英文闪现**：列表快速滚动时，新生成的控件最多 220 ms 后才被换成中文。
4. **只适配 WPF + .NET Framework 4.x**：如果上游哪天迁到 .NET 8 自包含或换 UI 框架，装载层需要重写。
5. 需要多一个启动器（可以建快捷方式）。

---

## 许可

本项目代码与中文内容：[MIT](LICENSE)，Copyright (c) 2026 GuiGe101。

`data/CustomSettingNames.zh.xml` 与 `data/csn_cache.json` 由上游的 `CustomSettingNames.xml` / `Reference.xml` 翻译派生，原始数据版权归 Orbmu2k 及 nvidiaProfileInspector 贡献者（MIT）。归属与派生说明见 [NOTICE](NOTICE)。

本项目与 NVIDIA 公司无关，不修改驱动、不修改注册表、不联网。

---

## 相关

- 上游项目：[Orbmu2k/nvidiaProfileInspector](https://github.com/Orbmu2k/nvidiaProfileInspector)
- 上游许可：[MIT](https://raw.githubusercontent.com/Orbmu2k/nvidiaProfileInspector/master/LICENSE)
