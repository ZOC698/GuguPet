# GuguPet for Codex · 咕嘎独立桌宠

**简体中文** | [English](README.en.md) | [日本語](README.ja.md)

`GuguPet for Codex` 是一个原生 Windows WPF 桌宠播放器，使用现有 Codex Pet v2 咕嘎图集，不修改 Codex 或原始 Pet 文件。

![咕嘎头像](Assets/gugu-icon.png)

## 演示

[![GuguPet for Codex 动作演示](docs/media/gugupet-for-codex-preview.png)](docs/media/gugupet-for-codex-demo.mp4)

上图可点击播放 16 秒真实运行录像。录像由隔离的演示模式直接捕获咕嘎窗口，只包含咕嘎和纯色背景；不读取 Codex 会话，也不录制桌面、控制台或其他窗口。

> 非官方同人项目，与 OpenAI、Codex、哔哩哔哩及角色原作者没有隶属或背书关系。

## 下载与运行

从仓库的 **Releases** 页面下载 `GuguPet-Windows-x64-*.zip`，解压后运行 `GuguPet.exe`。当前便携包为自包含 Windows x64 构建，不要求用户另外安装 .NET。

当前发布包尚未进行 Authenticode 数字签名。首次运行可能出现 Windows SmartScreen 提示；请从本仓库下载并核对 Release 中公布的 SHA-256。

## 内置行为

- **3D 参数化豆豆眼咕嘎 · 光标伴行模式**：内置纯 C# 实时 3D 软光栅企鹅模型（水滴企鹅兜帽、三角形橘嘴、3D 外翘发尾、蓝白不对称发卡、金属银灰项圈斜扣圆环、三趾脚丫与白色贴纸描边），提供经典 / 月光 / 粉糖 / 冰霜 4 套配色与三档尺寸
- 3D 光标模式全程点击穿透、自适应多屏 DPI，支持摇摆追鼠标、左/右/中键拍爪、拖动抱 3D 饼干、滚轮前滚翻、摸头呼噜飘爱心、轻晃转圈/狂晃晕倒、音量键叫 `GUGA!`、静止打盹 `Zzz`、纯代码合成音效、可选逗宠指针（饼干/激光点/小鱼干）与截图录屏自动隐身；按 `Alt + P`（或 `Alt + 鼠标中键`）随时呼出控制台，一键切回传统 2D 桌宠
- 待机动画
- 悬停跳跃
- 左键拖动时，咕嘎会被拎住企鹅头套悬起并随方向侧身；每次拖动随机使用普通表情，或 `><` 挤眼并晃动双鳍袖，主动漫步仍使用原步行动画
- 初次启动挥手
- 启动咕嘎程序时播放约 5 秒的猫眼登场：等待、推箱、爬上行李箱、贴近镜头并眨眼；可在控制台关闭或随时预览，按 Esc 跳过
- 默认启动后只显示咕嘎，不弹出控制台；可在“咕嘎登场动画”设置中恢复随启动显示控制台
- 16方向鼠标注视
- 鼠标注视使用窗口本地坐标和逐显示器 DPI 换算，支持不同缩放比例与多显示器
- `running`、`waiting`、`failed`、`review` 和任务中止后的专用摊手动画
- 鼠标注视为低优先级待机反应，停止移动后按可调时间自动恢复待机
- 默认只读监听 `%USERPROFILE%\.codex\sessions`，自动响应 Codex 开始、完成和错误事件
- 自动连接本机 DSH 的正式事件接口（优先 `127.0.0.1:5556`，兼容 `3080`），连接后完全由 WebSocket 事件驱动，不按秒扫描进程或压缩会话文件
- 从公开的 `agent_message` 事件提取安全进度摘要，在咕嘎旁显示临时气泡
- 控制台合并显示最多 8 个 Codex / DSH 任务的状态、标题与公开进度，不读取或展示内部推理
- Codex 与 DSH 使用两个可同时出现的独立气泡；点击哪个气泡就返回对应应用
- 支持 Antigravity 独立消息气泡（紫色 AG 标记），可与 Codex、DSH 同时显示；点击可返回 Antigravity。控制台的“显示 Antigravity 消息”可独立关闭此集成
- 点击实时进度气泡会恢复并唤起 Codex 主窗口；Codex 未运行时尝试从开始菜单启动
- 右键打开即时控制面板
- 尺寸、透明度、速度、置顶和减少动态效果调节
- 扩展动作包含弹吉他、戴耳机听歌、敲迷你架子鼓、吃饼干、三种睡姿、需要输入、喝水、伸懒腰、坐着思考，以及专用摸头/护肚反应
- 可在控制台即时预览扩展动作，也可设置待机随机播放间隔
- 音乐联动默认关闭；用户开启后，通过 Windows 系统媒体会话事件读取播放/暂停状态和播放器公开的曲名、歌手、来源，播放时在耳机与架子鼓动画之间切换，并提供上一首、播放/暂停、下一首控制
- 音乐联动不录音、不分析音频、不按秒轮询；Codex / DSH 工作状态、用户交互和手动动作优先于音乐动画
- 可在桌面工作区内随机选择目标并走动，支持开关与移动速度调节
- 工作中按托腮 50%、线圈眼 30%、星星眼 20% 加权随机切换，思考素材逐帧保持相同体积和位置
- 需要输入时在挥手与“举鳍—探头—轻敲—等待”之间随机；完成时随机星星眼、跳跃或吃饼干
- 长时间运行会短暂托腮、喝水或伸懒腰，然后继续思考；收到新进度会先抬头回应再恢复
- 单击头部摸头、双击肚子触发护肚反应；拖动松手后有衰减惯性
- 可把控制台里的饼干拖到咕嘎身上；鼠标靠近脚边时咕嘎低头观察
- 长时间无操作会随机侧睡、趴窝或仰睡；快速鼠标追逐默认关闭并可单独开启
- 可选屏幕边缘动作：走到边缘、探头，从侧睡、趴窝、仰睡中等概率选择一种，再爬回工作区
- 文件拖到咕嘎身上会复制为文件投递数据并打开 Codex，气泡提示在输入框粘贴
- 状态气泡支持需要输入/失败处理按钮、完成摘要，以及最多 8 个任务的优先级排序和左右切换
- 咕嘎右键菜单提供“新建 Codex 任务”“打开 DSH”“打开 Antigravity”“投喂饼干”和“打开控制台”等常用入口；打开 Antigravity 时优先唤起已有窗口，未运行时启动应用

## 状态桥接

Antigravity 集成只读访问 `%USERPROFILE%\.gemini\antigravity\conversation_summaries.db` 和 `brain\<会话ID>\.system_generated\logs\transcript.jsonl`。它用 Windows 文件变更事件和应用退出事件更新状态，空闲时不定时扫描；仅显示公开的模型回复正文，忽略 `thinking`、系统消息与工具结果。任务仍在运行时不会因固定超时恢复待机，完成和中止反应会短暂显示后自动结束。此集成使用 Windows 内置 SQLite，不需要安装 Hook、插件或额外运行时。

控制台中的“自动同步”默认开启。Codex 或 DSH 开始任务时切换为 `running`，请求输入/批准时切换为 `waiting`，完成后短暂切换为 `review`，明确错误切换为 `failed`。Codex 集成只读访问会话日志；DSH 集成只连接本机回环地址上的 `session.list` 与两个下行事件流，不提交提示词或回答，也不读取 DSH 凭据和压缩日志。两者都不读取或展示内部推理。

“系统集成”中的“随 Codex 启动咕嘎（无需 Hook）”默认关闭。用户主动启用后，程序把唯一的启动监听器安装到 `%LOCALAPPDATA%\GuguPet\Launcher`，注册普通的用户级 Windows 启动项，并由隐藏监听模式等待 `ChatGPT.exe`；检测到 Codex 桌面端启动时再显示咕嘎。新版启动时会自动接管旧监听器，避免旧版本继续拉起旧咕嘎。取消勾选会删除启动项并停止监听器，不需要修改 `hooks.json` 或进入 Codex CLI 信任命令。

同一区域提供“自动下载更新（安装前确认）”，默认关闭。开启后咕嘎每 6 小时检查一次本仓库最新的正式 GitHub Release；发现新版本后只下载 Windows x64 包，并在 SHA-256 校验通过后询问是否安装。用户确认后，独立更新器会原地替换固定程序目录，把上一版集中保存到同级 `GuguPet-rollback\previous`，并只保留最近一个回滚版本。设置保存在 `%LOCALAPPDATA%\GuguPet`，不会随便携程序目录一起被覆盖。也可在不开启自动检查时使用“立即检查更新”。

## 语言包

便携版在第一次启动时读取 Windows 的界面语言（`.NET CurrentUICulture`），依次匹配完整区域代码和语言代码。当前内置：

- `Locales/zh-CN.json`：简体中文
- `Locales/en-US.json`：English
- `Locales/ja-JP.json`：日本語

未匹配到的语言回退到英文。用户可以在“系统集成 → 语言”中覆盖自动选择，重启咕嘎后生效。

新增语言不需要修改程序：复制任一 JSON 文件，修改 `culture`、`displayName` 和 `strings`，文件名建议使用标准区域代码（例如 `ko-KR.json`）。非中文语言包缺少的键会回退到英文，再回退到程序中的中文原文；单个语言包上限为 2 MB，格式错误的文件会被安全忽略。

需要由其他程序主动控制时，也可以编辑 `%LOCALAPPDATA%\GuguPet\bridge-state.json`：

```json
{
  "state": "running",
  "message": "正在处理任务"
}
```

支持的状态：`idle`、`running-right`、`running-left`、`waving`、`jumping`、`failed`、`waiting`、`running`、`review`、`interrupted`。

文件保存后会自动热更新。任何本地脚本都可以通过写入这个文件控制桌宠。

## 开发运行

```powershell
dotnet run --project .\GuguPet.csproj
```

维护者可用 `--demo-capture` 启动只展示咕嘎动作的隔离录制模式。该模式使用独立实例、纯色窗口背景，并禁用会话监听、状态桥、随机移动与鼠标注视；它不面向普通用户启动流程。

## 发布

```powershell
.\scripts\build-release.ps1 -OutputDirectory artifacts
```

维护者更新本机正在使用的开发版时，应运行整包更新脚本，不要只复制 `GuguPet.dll`：

```powershell
.\scripts\update-local-install.ps1
```

该脚本从同一次构建同步主程序、固定位置启动监听器、独立更新器、语言包及自包含运行时。活动版本固定安装到 `release\GuguPet-current`，上一版放入 `release\GuguPet-rollback\previous`，每次只保留一个回滚版本；安装后逐文件校验，并同步桌面快捷方式与监听器目标。现有历史版本目录及主程序、素材保持不变，但会移除其中不再活动的旧监听器 EXE，防止 Windows 恢复旧后台程序。

## 隐私、安全与许可

- [隐私说明](PRIVACY.md)
- [安全策略](SECURITY.md)
- [卸载说明](UNINSTALL.md)
- [Code signing policy](CODE_SIGNING_POLICY.md)
- 源代码与项目内 AI 生成美术素材均使用 [MIT License](LICENSE)
- 素材来源和第三方权利边界参见 [Asset notice](ASSET_NOTICE.md)

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).
