# GitHubDesktop-Hans

[![Latest Release](https://img.shields.io/github/v/release/wujie-5/GitHubDesktop-Hans?label=Release&color=blue)](https://github.com/wujie-5/GitHubDesktop-Hans/releases/latest)
[![Build](https://github.com/wujie-5/GitHubDesktop-Hans/actions/workflows/build.yml/badge.svg)](https://github.com/wujie-5/GitHubDesktop-Hans/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

给 **Windows 版 GitHub Desktop** 做简体中文汉化的单文件工具：**双击即用、零依赖、应用更新后自动重新汉化**。

> 形态参考 [Antigravity-Hans](https://github.com/yuexps/Antigravity-Hans)：单文件 + 托盘 + 后台守护 + 一键还原 + 命令行参数。本项目不含其代码，仅借鉴交互形态。

![工具界面](docs/screenshots/tool-ui.png)

![汉化效果](docs/screenshots/desktop-zh.png)

## 特性

- **单文件 exe**：47 MB，自包含 .NET 运行时，不装 Node.js / Python，双击就跑
- **自动保持汉化**：托盘守护每 5 秒检查一次，官方更新生成新版本目录后静默重新打补丁，旧备份自动清理
- **一键还原**：改前把原版文件备份到 `%LOCALAPPDATA%\GitHubDesktopHans\backup\<版本>\` 并记录 SHA-256，随时可逐字节还原
- **失败自愈**：替换后体积异常即中止；本机有 Node.js 时额外做 `node --check` 语法校验；任何一步失败自动回滚
- **命中率优化**：针对 GitHub Desktop 4.x 把 `…` 写成 `\u2026` 转义的改动做了预处理，规则命中率从 76% / 88.6% 提到 94.9% / 94.0%

## 下载

前往 [Releases](../../releases/latest) 下载 `GitHubDesktop-Hans.exe`，双击运行即可。

> 需要 Windows 10/11（x64）。GitHub Desktop 官方版需已安装。

## 使用

| 场景 | 做法 |
| --- | --- |
| 第一次汉化 | 双击 exe → 点「一键汉化」 |
| 日常保持汉化 | 默认已开启「自动汉化」：开机自启 + 更新后自动补丁，无需再操作 |
| 恢复英文 | 点「还原原版」 |
| 不要后台 | 点「关闭自动汉化」，同时取消开机自启 |

应用正在运行时工具会自动关闭它再改文件；关不掉时会提示手动退出。

### 命令行

```
GitHubDesktop-Hans.exe                打开图形界面
GitHubDesktop-Hans.exe --patch        直接汉化（静默，退出码 0/1）
GitHubDesktop-Hans.exe --restore      还原英文原版
GitHubDesktop-Hans.exe --status       查询状态（写入日志）
GitHubDesktop-Hans.exe --auto on|off  开启/关闭自动汉化（含开机自启）
GitHubDesktop-Hans.exe --shortcut     创建桌面与开始菜单快捷方式
GitHubDesktop-Hans.exe --uninstall    关闭自启 + 还原原版
GitHubDesktop-Hans.exe --stop         结束后台托盘/守护实例
GitHubDesktop-Hans.exe --tray         仅托盘运行（开机自启用）
```

数据目录 `%LOCALAPPDATA%\GitHubDesktopHans\`：`backup\<版本>\`（原版文件 + SHA-256 清单）、`hans.log`、`settings.json`、`state.json`。

## 工作原理

1. **定位**：扫描 `%LOCALAPPDATA%\GitHubDesktop\app-*`，取最高版本。4.x 的 `resources/app` 是解包目录（不是 `app.asar`），可直接修改 `main.js`（原生菜单）与 `renderer.js`（界面文案）。
2. **排版字符反解**：4.x 打包时把 `…`、`’` 等字符写成 `\u2026` 形式，而社区规则表用的是字面字符，直接匹配会大面积落空 —— 这是第三方工具在 4.x 上失效的根因。本工具在替换前先反解，命中率因此显著提升。
3. **规则替换**：内置 1100+ 条规则。基础规则来自开源项目 [cngege/GitHubDesktop2Chinese](https://github.com/cngege/GitHubDesktop2Chinese)（Apache-2.0）；另有 27 条 4.x 补充与中文润色规则。
4. **兜底校验**：体积异常中止 → 语法校验 → 失败自动从纯净备份还原。
5. **自动守护**：后台定时检查「新版本目录 + 应用未运行」，满足条件即自动补丁。

## 已验证

- C# 引擎输出与 Node 参考实现 **逐字节一致**（`main.js`、`renderer.js` 的 SHA-256 相同）
- 汉化 → 还原 → 再汉化往返正常，还原后与原版哈希一致
- 规则命中率：菜单 129/136、界面 991/1054；未命中的多为开发/测试菜单和内部状态码（如 `"Modified"` 被 `===` 比较，翻译反而会破坏功能）
- 应用启动日志无 error，界面与菜单栏均为中文

## 从源码构建

需要 .NET SDK 10。

```powershell
dotnet publish src/GitHubDesktopHans/GitHubDesktopHans.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist
```

`tools/` 下保留了 Node 版规则引擎（用于校验 C# 输出、批量调试规则）与命令行安装器：

```bash
node tools/apply-rules.mjs --app-dir <资源目录> --out-dir <输出目录> --json src/GitHubDesktopHans/rules/localization.json --extra src/GitHubDesktopHans/rules/extra.json
```

## 已知限制

- 规则基于 **GitHub Desktop 4.0.2-beta1（Windows）** 实测，其他版本命中率可能不同，但备份/回滚机制保证不会把应用改坏
- 系统对话框（文件选择器、Windows 通知）、仓库名/分支名、应用名 `GitHub Desktop` 本身不翻译
- 仅支持 Windows；macOS 版目录结构不同，未适配

## 免责声明

本项目为非官方汉化工具，与 GitHub, Inc. 无关。它只修改本机安装目录内的 `main.js` 与 `renderer.js` 两个文件，不改安装包、不联网上传任何数据。请在理解上述机制的前提下使用。

## 鸣谢与许可

- 基础翻译规则：[cngege/GitHubDesktop2Chinese](https://github.com/cngege/GitHubDesktop2Chinese)（Apache-2.0）
- 交互形态灵感：[yuexps/Antigravity-Hans](https://github.com/yuexps/Antigravity-Hans)
- 本项目代码：[MIT](LICENSE)；第三方规则许可说明见 [NOTICE](NOTICE)
