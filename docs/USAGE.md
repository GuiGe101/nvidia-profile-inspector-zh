# 使用说明

## 安装

1. 从上游下载 NVIDIA Profile Inspector `v3.0.2.1`，解压到任意目录（下文叫「安装目录」）；
2. 把下面三样放进安装目录：

   | 文件 | 说明 |
   |---|---|
   | `NvidiaProfileInspectorZh.exe` | 自己编译，或用别人编好的 |
   | `zh-CN.txt` | 界面词典（来自 `data/zh-CN.txt`） |
   | `CustomSettingNames.xml` | 中文说明数据（来自 `data/CustomSettingNames.zh.xml`，**必须改名成这个**） |

3. 双击 `NvidiaProfileInspectorZh.exe`。

原版 `nvidiaProfileInspector.exe` 不动，想用英文版直接双击它。

## 编译启动器

不需要 Visual Studio，用系统自带的 `csc.exe` + .NET Framework 参考程序集即可：

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-launcher.ps1 -OutDir dist
```

要带图标（图标从原程序里提取，本仓库不自带上游图标）：

```powershell
# 1) 编译提取器
csc /target:exe /out:IconExtract.exe tools\IconExtract.cs
# 2) 导出图标组（16/32/48 全部尺寸）
.\IconExtract.exe "安装目录\nvidiaProfileInspector.exe" assets\app.ico
# 3) 带图标重编
powershell -ExecutionPolicy Bypass -File tools\build-launcher.ps1 -OutDir dist -Icon assets\app.ico
```

## 各列的语言

| 位置 | 语言 | 说明 |
|---|---|---|
| 工具栏 / 菜单 / 对话框 / 提示 / 状态栏 | 中文 | 运行时替换，词典可改 |
| 设置名 | 英文原名 + 约 300 条常用项中文 | 保留英文便于对照教程与论坛 |
| 取值列 | 能匹配词典的中文（关闭 / 已启用 / 不可用 / 默认） | 长描述型取值保留英文，避免缝合句 |
| 说明 | 中文（806 条） | 数据层汉化，程序原生渲染 |
| 分组标题 | 中文（01 - 兼容性 …） | 同上 |

## 左下角黄色的「CSN 文件覆盖」

程序检测到目录里有外部 `CustomSettingNames.xml` 时会显示（程序原始行为，不是我们加的），意思是"元数据被本地覆盖了"，属于预期状态。点一下能看到它自己的说明。

## 想改

| 想改什么 | 改哪里 |
|---|---|
| 界面用词 | `zh-CN.txt`，一行 `英文=中文`，重启生效 |
| 某项说明 | `CustomSettingNames.xml` 里对应的 `<Description>` |
| 完全恢复英文说明 | 删掉或改名 `CustomSettingNames.xml` |
| 临时全英文界面 | 启动器加参数 `--zh-off` |

## 卸载

删掉这三个文件，其余都是原程序自己的：

```
NvidiaProfileInspectorZh.exe
NvidiaProfileInspectorZh.exe.config
zh-CN.txt
CustomSettingNames.xml
```

## 常见问题

**Q：启动闪一下就没了？**
看安装目录里的 `zh-launcher-error.log`，里面有原始堆栈。

**Q：启动器报"找不到 nvidiaProfileInspector.exe"？**
启动器必须和原 exe 放在同一个目录。

**Q：Windows 弹 SmartScreen？**
启动器是本地编译、未签名的程序，选「仍要运行」即可。

**Q：列表滚动时偶尔闪英文？**
扫描周期 220 ms，新生成的控件最多 0.22 秒后变中文。

**Q：为什么不直接把程序改成一个中文 exe？**
可以（上游 MIT 开源），但要改源码重新编译，每个新版都要重做。这套方案不碰二进制，能跟版本、能回退。
