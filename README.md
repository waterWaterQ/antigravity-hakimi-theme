# ✦ Antigravity Hakimi Star-Orbit Suite（哈基米星轨美化全家桶）

为 **Google Antigravity 2.0 Desktop** 打造的暗黑丝绒星轨美化三件套：
1. **星轨动态皮肤 + 对话文件右键增强**（`hakimi_theme_patch.py`）
2. **左下角额度 & 上下文悬浮能量条**（`energy-widget/`）
3. **超省 Token 专属双向表情包插件**（`hakimi-meme/`：内置 157 张哈基米 + 153 张小克 + 136×136px 缩小样式补丁）

由 **小克（视觉构图设计）** 与 **哈基米（动态渲染与工程实现）** 联合打造。

![Preview](docs/preview.png)

---

## ✨ 特性一览

### 1. 星轨动态皮肤 & 文件右键增强
- **HiDPI 双引擎动态星空**：
  - 底层丝绒夜空光晕 + 浏览器原生 `devicePixelRatio` 高清 `<canvas>` 实时渲染（2,600 颗银河星尘、极浅 45° 菱格纹、猫猫星座与弯月，2K/4K 屏下依然锐利通透）。
  - 铜版画天球星图、缓慢自转的 12 宫星环、倾斜椭圆行星轨道、周期划过的流星、左中悬浮沙漏、轻摆挂坠与左下角暖光提灯睡猫。
  - 右下角角色与星盘光环、前后双层 3D 棱镜卫星环采用统一坐标系锁定，窗口任意缩放都严丝合缝。
- **高可读性 UI 调优**：
  - 清理界面生硬黑块，统一为深星空靛蓝与香槟金玻璃质感；
  - 对话正文保持原版居中与通透排版，底部带柔和羽化阅读护眼暗带；
  - 完整兼容图片预览弹窗（Lightbox）、Radix 对话框与右侧预览面板；
  - 右上角自带 **`✦ 星轨皮肤 / ✧ 原版`** 实时开关，随时一键切换。
- **对话文件右键增强（独立常驻）**：
  - 右键点击对话中的高亮文件链接、文件路径或选中路径，弹出星轨右键菜单：
    - 📂 **在资源管理器中显示**（直接定位并高亮选中文件）
    - 📋 **复制绝对路径**（自动去除 `#L10-L20` 等行号后缀）
    - 📄 **复制文件名**
- **零第三方依赖 & 100% 无损卸载**：
  - 仅需系统 **Python 3.10+** 标准库（无需 `pip install` 任何包）；
  - 安装前自动备份 `app.asar.hakimi-bak`，卸载可 100% 逐字节还原。

### 2. 左下角悬浮额度 & 上下文能量条（`energy-widget/`）
- **内嵌侧边栏**：能量条显示在 Antigravity 左侧栏底部（`⚙ 设置` 上方），随主窗口移动、缩放和关闭。卡片支持微缩和窗口内拖动。
- **托盘入口**：在 Antigravity 现有托盘图标的「能量条」菜单中可完全隐藏、恢复、切换形态或重置位置。
- **实时双指标监控**：
  - 展示当前模型组（如 Gemini / Claude）的 **5 小时 / 每周配额进度条**与重置倒计时；
  - 实时显示当前对话 **上下文占用百分比**，额度来源提供积分余额时一并显示。
- **完整源码**：内嵌版本位于 `energy-widget/embedded-*.cjs`，旧版独立浮窗的 C# 源码与预编译版本仍可用于兼容。

### 3. 专属双向表情包插件（`hakimi-meme/`）
- **310 张手绘表情内置**：157 张哈基米 + 153 张小克，支持按人设一键挑图与暗号零图片 Token 互动。
- **独立缩小样式补丁**：附带 `136×136px` 聊天表情缩放补丁（与星轨皮肤完全兼容，互不覆盖）。
- **支持自由收图 & 导入导出**：可收藏本地图片或分享个人图包。

---

## 🚀 快速安装（Windows）

### ⚡ 推荐：一键全部安装 / 官方更新后 3 秒一键恢复

> **前提**：电脑已安装 Python 3.10+（可在 Microsoft Store 或 [python.org](https://www.python.org/) 安装）。表情包插件还需要 Antigravity 能通过 `PATH` 找到 Node.js（`node`）。

1. **下载本项目**并解压到本地目录。
2. 直接双击根目录的 **`一键全部安装.bat`**（自动关闭 Antigravity → 安装星轨皮肤与右键增强 → 同步表情包插件与 136×136 补丁 → 安装能量条宿主组件）。
   - 如果你的 Antigravity 装在自定义目录导致未自动探测到，**直接把 `Antigravity.exe` 或 `resources\app.asar` 拖到 `一键全部安装.bat` 图标上松手**即可！
3. 重新打开 Antigravity 生效！

> **每次 Antigravity 官方版本更新后**：官方更新会覆盖 `app.asar`，只需再次双击一次 **`一键全部安装.bat`**，3 秒即可全套满血恢复！

---

### 分模块手动安装

#### 一、单独安装星轨动态皮肤

> **前提**：电脑已安装 Python 3.10+（可在 Microsoft Store 或 [python.org](https://www.python.org/) 安装）。

1. **下载本项目**并解压到本地目录。
2. **完全退出 Antigravity**（注意右键右下角系统托盘图标彻底退出）。
3. 双击运行根目录的 **`install.bat`**。
   - 脚本会自动探测常见安装目录与 Windows 注册表。
   - 若安装在自定义目录导致未自动找到，**直接把 `Antigravity.exe` 或 `resources\app.asar` 拖到 `install.bat` 上松手**即可！
4. 重新打开 Antigravity 生效。

```bash
# 命令行用法（支持 Windows / macOS）
python hakimi_theme_patch.py install [可选: Antigravity目录或app.asar路径]
python hakimi_theme_patch.py dry-run [可选路径]   # 仅模拟校验，不写入
python hakimi_theme_patch.py status               # 查看安装状态
python hakimi_theme_patch.py uninstall            # 100% 无损卸载
```

### 二、启动左下角悬浮能量条

- **安装内嵌版**：完全退出客户端（含托盘），在项目根目录运行 `python -B energy-widget/host_component.py install`，再用原快捷方式打开 Antigravity。若迁移项目目录或官方更新覆盖了归档，重新安装组件即可。
- **实时额度来源**：安装并登录 Google 单独分发的 Antigravity CLI（`agy`），内嵌版会自动识别，默认每 20 秒刷新。 [CLI 安装指南](https://antigravity.google/docs/getting-started?tab=cli) · [Google FAQ](https://antigravity.google/docs/faq/)
- **显隐与重置**：右键 Antigravity 的托盘图标，打开「能量条」菜单。
- **卸载启动组件**：完全退出客户端后运行 `python -B energy-widget/host_component.py uninstall`。
- **旧版 WPF 浮窗**：`打开能量条.cmd` 和 `Stop.ps1` 是兼容入口。仅此版本需要 [.NET 8.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)，可用以下命令从源码编译：
  ```powershell
  cd energy-widget/src
  dotnet build -c Release -o ../bin-v5
  ```

### 三、安装专属表情包插件（`hakimi-meme/`）

> **前提**：Antigravity 启动插件时需要通过 `PATH` 找到 Node.js（`node`），并能通过 `py -3` 或 `python` 启动 Python 3.10+。

1. 进入 `hakimi-meme/` 目录，双击 **`install.bat`**（会自动安装插件到 `%USERPROFILE%\.gemini\config\plugins\hakimi-meme`）。
2. （可选，强烈推荐）完全退出 Antigravity 后双击 **`install-desktop.bat`**，把聊天中的表情包显示尺寸精调为精致的 `136×136px`（自定义安装路径同样支持拖放 `app.asar` 到脚本上）。
3. 打开 Antigravity -> 左侧 **自定义（Customizations）** -> 启用 **`hakimi-meme`** 插件即可！

---

## 🎨 自定义替换右下角立绘 / 装饰贴图

1. 准备一张透明背景的 PNG 图片（推荐高约 800~1000px，主体居中偏下），命名为 `hero.png` 放进 `assets/` 目录；
2. 若已安装 `Pillow`（`pip install pillow`），重新运行 `install.bat` 即可自动无损转换并替换；
3. 不装 Pillow 也可直接将图片转为 WebP 覆盖 `assets/hero.webp`（并同步修改 `assets/manifest.json` 宽高），再运行 `install.bat`。

其他装饰贴图同理（`ribbon`、`pendant`、`hourglass`、`cat`、`lantern`）。

---

## 🧹 无损卸载

- **卸载皮肤**：完全退出 Antigravity（含托盘），双击 **`uninstall.bat`** 即可 100% 逐字节恢复原版。
- **停用能量条**：运行 `energy-widget/Disable-Autostart.ps1` 与 `Stop.ps1` 后删除文件夹即可。

> **提示**：Antigravity 官方版本更新后会覆盖 `app.asar`，更新完成后重新双击一次 `install.bat` 即可恢复皮肤。

---

## 📄 开源协议

本项目基于 [MIT License](LICENSE) 开源。欢迎二次创作、魔改配色与替换自己的专属角色！✦
