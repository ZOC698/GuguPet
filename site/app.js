(() => {
  "use strict";

  const REPO = "ZOC698/GuguPet";
  const RELEASES_API = `https://api.github.com/repos/${REPO}/releases?per_page=8`;

  const FALLBACK = {
    stableTag: "v0.15.0",
    betaTag: "v0.16.0-beta.1",
    urls: {
      winStable: "https://github.com/ZOC698/GuguPet/releases/download/v0.15.0/GuguPet-Windows-x64-v0.15.0.zip",
      winReleasePage: "https://github.com/ZOC698/GuguPet/releases/tag/v0.15.0",
      macArm: "https://github.com/ZOC698/GuguPet/releases/download/v0.16.0-beta.1/GuguPet-macOS-arm64-v0.16.0-beta.1.dmg",
      macX64: "https://github.com/ZOC698/GuguPet/releases/download/v0.16.0-beta.1/GuguPet-macOS-x64-v0.16.0-beta.1.dmg",
      linuxAppImage: "https://github.com/ZOC698/GuguPet/releases/download/v0.16.0-beta.1/GuguPet-Linux-x64-v0.16.0-beta.1.AppImage",
      linuxTar: "https://github.com/ZOC698/GuguPet/releases/download/v0.16.0-beta.1/GuguPet-Linux-x64-v0.16.0-beta.1.tar.gz"
    }
  };

  const I18N = {
    zh: {
      htmlLang: "zh-CN",
      title: "GuguPet: 免费开源 3D & 2D 桌面陪伴小企鹅（Windows / macOS / Linux）",
      skip_link: "跳转到主要内容",
      nav_forms: "形态",
      nav_voices: "语音",
      nav_features: "功能",
      nav_download: "三端下载",
      btn_release_pet: "放出网页咕嘎",
      btn_recall_pet: "收回网页咕嘎",
      hero_title_1: "住在你桌面上的",
      hero_title_2: "3D 咕嘎小企鹅",
      hero_sub: "免费开源三端桌宠：3D 粘土、豆豆眼与经典 2D 一键切换，自带追光标、AI 编码任务同步、番茄钟与 39 条原创语音。",
      hero_watch: "观看 32 秒片花",
      trust_free: "MIT 免费开源",
      trust_local: "纯本地零遥测",
      trust_light: "自包含免装运行时",
      stage_badge_3d: "实时 3D 模型手办",
      stage_badge_bean: "3D 参数化豆豆眼",
      stage_badge_2d: "经典 2D 精灵",
      stage_tip: "拖我 360° 旋转，点我摸头",
      stage_tip_static: "点我摸摸头，听咕嘎叫",
      form_clay_short: "3D 粘土咕嘎",
      form_bean_short: "3D 豆豆眼",
      form_2d_short: "经典 2D",
      mq_1: "MIT 免费开源",
      mq_2: "39 条原创咕嘎语音",
      mq_3: "纯 C# + SkiaSharp 60fps",
      mq_4: "Windows / macOS / Linux",
      mq_5: "Codex / DSH / Antigravity 任务同步",
      btn_pause: "暂停",
      btn_resume: "继续",
      promo_title: "轻量顺滑，住在每个应用之上",
      promo_desc: "告别臃肿 Electron，由纯 C# 实时 3D 软光栅与 SkiaSharp 驱动，低占用 60fps 陪伴你写代码、刷网页与专注计时。",
      stat_forms: "款可切换形态",
      stat_modes: "种桌面陪伴模式",
      stat_voices: "条原创咕嘎语音",
      stat_os: "大桌面操作系统",
      forms_title: "三款形态，随时切换",
      forms_aside: "点击任意手办卡即可切换顶部展台预览",
      tag_clay: "11k 低模粘土",
      tag_bean: "纯数学参数化",
      tag_2d: "手绘经典精灵",
      card_clay_title: "3D 精致粘土咕嘎",
      card_clay_desc: "高还原低模 PBR 质感，内置动态像素级面部表情重绘与 4 套主题配色，360° 流畅转向。",
      card_bean_title: "3D 参数化豆豆眼",
      card_bean_desc: "实时椭圆体软光栅塑造：水滴企鹅兜帽、蓝白发卡、金属项圈斜扣与白色贴纸描边。",
      card_2d_title: "经典 2D 精灵咕嘎",
      card_2d_desc: "完整保留 16 方向鼠标注视、3 种睡姿、弹吉他、敲架子鼓与手绘质感动作循环。",
      expr_title: "实时动态表情、季节配饰与 3D 趣味特效",
      expr_laugh: "开心大笑，冬日围巾",
      expr_squeeze: "挤眼卖萌，圣诞帽",
      expr_pout: "鼓嘴生气，冰霜配色",
      expr_whimper: "委屈泪眼，月光配色",
      expr_starry: "星星眼，烟花与番茄钟",
      expr_sleep: "打盹梦境，夏日冰饮",
      voice_title: "点一点，试听 39 条原创咕嘎纯语音",
      voice_desc: "默认保留轻柔合成音效；开启语音包后，五大关键事件切换为 39 条不重复洗牌纯语音，日常点击与拖拽仍保留清脆触感且绝不打断语音。",
      voice_ready: "点按任意打击垫试听",
      snd_complete: "任务完成庆祝",
      snd_roll: "滚轮前滚翻",
      snd_pomo: "番茄钟专注结束",
      snd_dizzy: "狂晃晕倒转圈",
      snd_snore: "打盹小呼噜",
      feat_title: "双模式互动，工作与摸鱼都在线",
      bento_1_t: "自主漫步与持续追光标",
      bento_1_d: "默认自主桌面漫步，支持摸头、护肚、抛接饼干与惯性拖拽；一键切换点击穿透追光标模式，自动隐藏右下角 AI 气泡不挡视线。",
      bento_2_t: "活跃窗口边缘趴伏与探头",
      bento_2_d: "自动追踪前台活跃窗口顶边，咕嘎会爬上你的浏览器或编辑器顶栏趴下探头，拖动窗口时稳稳紧随。",
      bento_3_t: "AI 编码助手实时联动",
      bento_3_d: "纯本地只读监听 Codex、DSH 与 Antigravity 任务状态，运行中星星眼思考、等输入举牌、完成后放烟花，绝不读取隐私。",
      bento_4_t: "内置极简专注番茄钟",
      bento_4_d: "支持 25/5、50/10 与自定义专注周期，在咕嘎脚下悬浮极简倒计时胶囊，结束后燃放 3D 烟花并播放专属语音。",
      dl_title: "选择你的系统，免费下载",
      dl_sub: "下载链接自动同步 GitHub Releases 最新版本，所有安装包均附带 SHA-256 校验码。",
      badge_recommended: "推荐稳定版",
      badge_beta_all: "三端公测版",
      win_stable_desc: "现役原生 WPF + WinForms 旗舰版：自包含运行，解压双击 GuguPet.exe 即玩，无需安装 .NET。",
      btn_download_zip: "下载 Windows 稳定版 (.zip)",
      win_beta_title: "查看所有版本与 SHA-256",
      win_note: "便携包尚未进行商业 Authenticode 签名，首次运行如遇 SmartScreen 提示，请核对 Release 中的 SHA-256 后点击“仍要运行”。",
      btn_release_notes: "查看 Release 说明与校验码",
      mac_arm_desc: "原生 ARM64 .dmg（Avalonia 11 + SkiaSharp），自包含零依赖，拖入「应用程序」即可。",
      btn_dl_mac_arm: "下载 Apple Silicon (.dmg)",
      mac_x64_desc: "原生 Intel x86_64 .dmg 公测安装包，同样包含全部 3D/2D 模型与 39 条语音包。",
      btn_dl_mac_x64: "下载 Intel Mac (.dmg)",
      mac_guide_title: "macOS 首次启动两步指引（开源未公证签名）",
      mac_guide_desc: "拖入 /Applications 后若提示无法验证开发者，在终端运行一次去隔离命令即可；自主漫步模式无需系统权限，开启追光标时再授辅助功能权限。",
      linux_appimage_desc: "单文件免安装，赋予可执行权限即可在 Ubuntu、Arch、Fedora 等发行版直接运行。",
      btn_dl_linux_appimage: "下载 AppImage",
      linux_tar_desc: "便携压缩包，解压后直接运行 ./GuguPet；不依赖 FUSE 环境也能轻松启动。",
      btn_dl_linux_tar: "下载便携包 (.tar.gz)",
      linux_guide_title: "Linux X11 / Wayland 说明与启动命令",
      linux_guide_desc: "X11 支持点击穿透追光标与窗口边缘趴伏；Wayland 下自主漫步、3D/2D 渲染、语音包与 AI 同步均开箱可用。音频自动探测 pw-play、paplay 与 aplay。",
      btn_copy: "复制命令",
      btn_copied: "已复制",
      fb_title: "参与 macOS / Linux 公测反馈",
      fb_desc: "遇到任何显示或权限问题？点击控制面板中的「复制诊断信息」（自动脱敏，不含个人路径），粘贴到公测 Issue 即可帮助修复。",
      fb_btn: "提交公测反馈",
      footer_disclaimer: "非官方免费开源同人项目（MIT License），与 OpenAI、Codex、哔哩哔哩及角色原作者没有隶属或背书关系。",
      footer_privacy: "隐私说明",
      footer_assets: "素材声明",
      cta_win: "下载 Windows 版",
      cta_mac: "下载 macOS 公测版",
      cta_linux: "下载 Linux 公测版",
      playing_prefix: "正在试听：",
      pat_tip: "咕嘎很开心，再点换一条",
      ticket_fmt: "{stable} 稳定版 / {beta} 三端公测"
    },
    en: {
      htmlLang: "en",
      title: "GuguPet: Free 3D & 2D Desktop Companion for Windows, macOS & Linux",
      skip_link: "Skip to main content",
      nav_forms: "Forms",
      nav_voices: "Voices",
      nav_features: "Features",
      nav_download: "Download",
      btn_release_pet: "Release Web Gugu",
      btn_recall_pet: "Recall Web Gugu",
      hero_title_1: "Your 3D Penguin",
      hero_title_2: "Desk Buddy",
      hero_sub: "Free MIT desktop companion across Windows, macOS & Linux: switch 3D Clay, 3D Bean & 2D forms with AI coding sync, Pomodoro & 39 original voices.",
      hero_watch: "Watch 32s Promo",
      trust_free: "MIT Open Source",
      trust_local: "Local-only, zero telemetry",
      trust_light: "Self-contained build",
      stage_badge_3d: "Live 3D Figurine",
      stage_badge_bean: "3D Parametric Bean",
      stage_badge_2d: "Classic 2D Sprite",
      stage_tip: "Drag 360° or click to pat",
      stage_tip_static: "Click to pat & hear Gugu",
      form_clay_short: "3D Clay",
      form_bean_short: "3D Bean",
      form_2d_short: "Classic 2D",
      mq_1: "MIT Open Source",
      mq_2: "39 Original Gugu Voices",
      mq_3: "Pure C# + SkiaSharp 60fps",
      mq_4: "Windows / macOS / Linux",
      mq_5: "Codex / DSH / Antigravity Sync",
      btn_pause: "Pause",
      btn_resume: "Resume",
      promo_title: "Lightweight and silky over every app",
      promo_desc: "No heavy Electron runtime. Driven by a pure-C# real-time 3D software rasterizer and SkiaSharp for 60fps companionship while you code or focus.",
      stat_forms: "Switchable Forms",
      stat_modes: "Companion Modes",
      stat_voices: "Original Voice Clips",
      stat_os: "Desktop OS Platforms",
      forms_title: "Three forms, instant switch",
      forms_aside: "Click any collector card to preview above",
      tag_clay: "11k Low-Poly Clay",
      tag_bean: "Parametric 3D",
      tag_2d: "Hand-Drawn 2D",
      card_clay_title: "3D Clay Gugu",
      card_clay_desc: "11k-poly figurine with soft studio clay shading, live pixel-level facial expressions, 4 color skins, and 360° turns.",
      card_bean_title: "3D Parametric Bean Gugu",
      card_bean_desc: "Pure analytical 3D geometry with teardrop hood, cyan hairpin, metallic clasp collar, and die-cut outline.",
      card_2d_title: "Classic 2D Sprite Gugu",
      card_2d_desc: "Includes 16-direction cursor gaze, 3 sleeping poses, guitar and drums performances, and illustrated loops.",
      expr_title: "Live Dynamic Expressions, Seasonal Accessories & 3D FX",
      expr_laugh: "Laugh, Winter Scarf",
      expr_squeeze: "Squeeze, Santa Hat",
      expr_pout: "Pout, Glacier Skin",
      expr_whimper: "Teary, Moonlight Skin",
      expr_starry: "Starry, Pomodoro FX",
      expr_sleep: "Dream Bubble, Iced Drink",
      voice_title: "Try the 39 Original Gugu Voice Clips",
      voice_desc: "Defaults to soft procedural synth SFX. Enable the opt-in voice pack to unlock 39 pure-vocal clips across 5 key events, while clicks keep crisp SFX that never cut off vocals.",
      voice_ready: "Tap any sampler pad to listen",
      snd_complete: "Task Complete",
      snd_roll: "Wheel Somersault",
      snd_pomo: "Pomodoro Finished",
      snd_dizzy: "Dizzy Tumble",
      snd_snore: "Sleepy Snore",
      feat_title: "Two modes for deep work and desk breaks",
      bento_1_t: "Autonomous Roam & Follow Cursor",
      bento_1_d: "Roams freely with head-pats, cookie tosses, and inertia drags, or switch to click-through Follow Cursor which auto-hides AI bubbles.",
      bento_2_t: "Active Window Edge Perch & Peek",
      bento_2_d: "Tracks the foreground window top bar so Gugu hops up to perch or peek over your editor and follows as you drag it.",
      bento_3_t: "Read-Only AI Assistant Sync",
      bento_3_d: "Observes local Codex, DSH, and Antigravity sessions read-only: starry thinking eyes while running, waiting signs, fireworks on finish.",
      bento_4_t: "Built-In Pomodoro Focus Timer",
      bento_4_d: "25/5, 50/10, and custom presets with a sleek countdown pill beneath Gugu's feet, celebrating each focus session with 3D fireworks.",
      dl_title: "Download Free for Your Desktop",
      dl_sub: "Links sync automatically with the latest GitHub Releases, with SHA-256 checksums for every package.",
      badge_recommended: "Stable Release",
      badge_beta_all: "3-OS Beta",
      win_stable_desc: "Native Windows WPF + WinForms portable build. Unzip and run GuguPet.exe directly with no .NET install required.",
      btn_download_zip: "Download Windows Stable (.zip)",
      win_beta_title: "All Releases & SHA-256 Checksums",
      win_note: "Unsigned community build: if SmartScreen prompts on first run, verify the SHA-256 published on GitHub Releases.",
      btn_release_notes: "View Release Notes & Checksums",
      mac_arm_desc: "Native Apple Silicon .dmg (Avalonia 11 + SkiaSharp), self-contained with all 3 models and 39 voice clips.",
      btn_dl_mac_arm: "Download Apple Silicon (.dmg)",
      mac_x64_desc: "Native Intel x86_64 .dmg beta build with the full 3D/2D engine and sound pack.",
      btn_dl_mac_x64: "Download Intel Mac (.dmg)",
      mac_guide_title: "macOS First-Launch Guide (Ad-Hoc Signed Beta)",
      mac_guide_desc: "Drag GuguPet.app to /Applications. If macOS warns the app is unverified, run this command once. Autonomous mode needs zero permissions.",
      linux_appimage_desc: "Single-file portable AppImage tested on Ubuntu and Xvfb: mark executable and launch directly.",
      btn_dl_linux_appimage: "Download AppImage",
      linux_tar_desc: "Portable .tar.gz archive: extract and run ./GuguPet with no FUSE requirement.",
      btn_dl_linux_tar: "Download Portable (.tar.gz)",
      linux_guide_title: "Linux X11 / Wayland Notes & Quick Start",
      linux_guide_desc: "X11 supports full click-through Follow Cursor and active-window perch. On Wayland, Autonomous mode, 3D/2D rendering, voices, and AI sync work out of the box.",
      btn_copy: "Copy",
      btn_copied: "Copied",
      fb_title: "Testing on macOS or Linux?",
      fb_desc: "Spot an issue? Click Copy Diagnostic Report inside the Control Panel (100% sanitized, zero personal paths) and paste it into our Beta Issue form.",
      fb_btn: "Report Beta Feedback",
      footer_disclaimer: "Unofficial free open-source fan project (MIT License). Not affiliated with or endorsed by OpenAI, Codex, Bilibili, or the original character creators.",
      footer_privacy: "Privacy",
      footer_assets: "Asset Notice",
      cta_win: "Download for Windows",
      cta_mac: "Download macOS Beta",
      cta_linux: "Download Linux Beta",
      playing_prefix: "Playing: ",
      pat_tip: "Gugu is happy, click again!",
      ticket_fmt: "{stable} Stable / {beta} 3-OS Beta"
    },
    ja: {
      htmlLang: "ja",
      title: "GuguPet: 無料・オープンソースの 3D & 2D デスクトップ相棒（Windows / macOS / Linux）",
      skip_link: "メインコンテンツへ移動",
      nav_forms: "フォーム",
      nav_voices: "ボイス",
      nav_features: "機能",
      nav_download: "ダウンロード",
      btn_release_pet: "ページに放す",
      btn_recall_pet: "ボックスに戻す",
      hero_title_1: "デスクトップに住む",
      hero_title_2: "3D 咕嘎ペンギン",
      hero_sub: "無料・MIT オープンソースの三端デスクトップペット。3D クレイ・豆目・2D を即切替し、カーソル追従、AI 連携、ポモドーロと 39 ボイスを搭載。",
      hero_watch: "32 秒 PV を見る",
      trust_free: "MIT 無料オープンソース",
      trust_local: "完全ローカル動作",
      trust_light: "自己完結ビルド",
      stage_badge_3d: "リアルタイム 3D フィギュア",
      stage_badge_bean: "3D パラメトリック豆目",
      stage_badge_2d: "クラシック 2D スプライト",
      stage_tip: "360° 回転・クリックで頭なで",
      stage_tip_static: "クリックで頭なで＆ボイス",
      form_clay_short: "3D クレイ",
      form_bean_short: "3D 豆目",
      form_2d_short: "クラシック 2D",
      mq_1: "MIT 無料オープンソース",
      mq_2: "39 種のオリジナルボイス",
      mq_3: "純 C# + SkiaSharp 60fps",
      mq_4: "Windows / macOS / Linux",
      mq_5: "Codex / DSH / Antigravity 連携",
      btn_pause: "一時停止",
      btn_resume: "再生",
      promo_title: "軽快なめらか、あらゆるアプリの上で",
      promo_desc: "重い Electron を使わず、純 C# のリアルタイム 3D ソフトラスタライザー＋SkiaSharp で 60fps 低負荷動作します。",
      stat_forms: "種類の切替フォーム",
      stat_modes: "つのデスクトップモード",
      stat_voices: "種のオリジナルボイス",
      stat_os: "大デスクトップ OS",
      forms_title: "3 つの姿、ワンクリックで切替",
      forms_aside: "カードをクリックして上部ステージで確認",
      tag_clay: "11k クレイ造形",
      tag_bean: "数式 3D 豆目",
      tag_2d: "手描きクラシック 2D",
      card_clay_title: "3D クレイ咕嘎",
      card_clay_desc: "約 11k ポリゴンのしっとり粘土質感。動的ピクセル表情描画と 4 種のスキンで 360° なめらかに動きます。",
      card_bean_title: "3D パラメトリック豆目",
      card_bean_desc: "純数式 3D で造形した雫型フード、水色＆白のヘアピン、メタリック首輪と白ステッカー縁取り。",
      card_2d_title: "クラシック 2D スプライト",
      card_2d_desc: "16 方向のマウス追視、3 種類の寝姿、ギター＆ドラム演奏など定番 2D アニメーションをすべて収録。",
      expr_title: "リアルタイム動的表情・季節アクセサリー＆ 3D 演出",
      expr_laugh: "笑顔、冬マフラー",
      expr_squeeze: "ぎゅっと目、サンタ帽",
      expr_pout: "ぷんすか、グレーシャー",
      expr_whimper: "うるうる涙、ムーンライト",
      expr_starry: "星目、花火とポモドーロ",
      expr_sleep: "夢バブル、夏ドリンク",
      voice_title: "タップして 39 種のオリジナルボイスを試聴",
      voice_desc: "既定はやさしい合成効果音。ボイスパックをオンにすると、5 大イベントが 39 種の純ボイス（漏れなしシャッフル）に切り替わり、日常操作音はボイスを遮りません。",
      voice_ready: "パッドを押して試聴",
      snd_complete: "タスク完了お祝い",
      snd_roll: "ホイール前転",
      snd_pomo: "ポモドーロ終了",
      snd_dizzy: "ぐるぐる転倒",
      snd_snore: "うたた寝の寝息",
      feat_title: "集中にも息抜きにも合うデュアルモード",
      bento_1_t: "自律お散歩とカーソル追従",
      bento_1_d: "通常はお散歩・頭なで・慣性ドラッグ・クッキー投げに対応。クリック透過のカーソル追従中は AI 吹き出しを自動非表示にします。",
      bento_2_t: "アクティブウィンドウ縁での待機＆のぞき込み",
      bento_2_d: "前面ウィンドウの上端を追跡し、エディタやブラウザの上に乗ったり顔を出したりします。",
      bento_3_t: "AI アシスタント読み取り専用連携",
      bento_3_d: "Codex・DSH・Antigravity のローカル状態を安全に監視。実行中は星目、入力待ちはプラカード、完了時は花火で反応します。",
      bento_4_t: "内蔵ミニマル・ポモドーロタイマー",
      bento_4_d: "25/5・50/10・カスタム時間に対応。咕嘎の足元にカウントダウンを表示し、終了時は花火と音声でお知らせします。",
      dl_title: "お使いの OS を選んで無料ダウンロード",
      dl_sub: "GitHub Releases の最新版へ自動同期。すべてのパッケージに SHA-256 チェックサムを添付しています。",
      badge_recommended: "推奨安定版",
      badge_beta_all: "3 OS ベータ版",
      win_stable_desc: "Windows ネイティブ WPF + WinForms 安定版。解凍して GuguPet.exe を起動するだけですぐ遊べます。",
      btn_download_zip: "Windows 安定版をダウンロード (.zip)",
      win_beta_title: "全リリースと SHA-256 確認",
      win_note: "商用署名のないコミュニティ配布版です。初回起動時に SmartScreen が出た場合は GitHub Releases の SHA-256 を確認してください。",
      btn_release_notes: "リリースノートとチェックサムを見る",
      mac_arm_desc: "Apple Silicon (M1 / M2 / M3 / M4) ネイティブ .dmg（Avalonia 11 + SkiaSharp）。3 モデル＆39 ボイスを内蔵。",
      btn_dl_mac_arm: "Apple Silicon 版 (.dmg)",
      mac_x64_desc: "Intel Mac 向けネイティブ x64 .dmg ベータ版。全機能を利用できます。",
      btn_dl_mac_x64: "Intel Mac 版 (.dmg)",
      mac_guide_title: "macOS 初回起動ガイド（Ad-hoc 署名ベータ版）",
      mac_guide_desc: "GuguPet.app を /Applications にドラッグ後、警告が出た場合はターミナルで下のコマンドを 1 回実行してください。自律お散歩モードは権限不要です。",
      linux_appimage_desc: "実行権限を付けるだけで Ubuntu・Arch・Fedora などでそのまま起動できる単一 AppImage。",
      btn_dl_linux_appimage: "AppImage をダウンロード",
      linux_tar_desc: "解凍して ./GuguPet を実行できるポータブル版。FUSE 不要です。",
      btn_dl_linux_tar: "ポータブル版 (.tar.gz)",
      linux_guide_title: "Linux X11 / Wayland 案内＆起動コマンド",
      linux_guide_desc: "X11 ではクリック透過追従とウィンドウ端待機に対応。Wayland でも自律お散歩・3D/2D 描画・ボイス・AI 連携が動作します。",
      btn_copy: "コピー",
      btn_copied: "コピー済み",
      fb_title: "macOS / Linux ベータテストにご協力ください",
      fb_desc: "不具合を見つけた場合は、コントロールパネルの「診断レポートをコピー」（個人情報自動マスク済み）を押して Issue へ貼り付けてください。",
      fb_btn: "ベータ不具合を報告",
      footer_disclaimer: "非公式の無料オープンソース同人プロジェクト（MIT License）です。OpenAI、Codex、bilibili およびキャラクター原作者とは関係ありません。",
      footer_privacy: "プライバシー",
      footer_assets: "素材表記",
      cta_win: "Windows 版をダウンロード",
      cta_mac: "macOS ベータ版をダウンロード",
      cta_linux: "Linux ベータ版をダウンロード",
      playing_prefix: "再生中：",
      pat_tip: "咕嘎が喜んでる！（もう一度クリック）",
      ticket_fmt: "{stable} 安定版 / {beta} 3 OS ベータ"
    }
  };

  const PREVIEW_IMAGES = {
    clay: { src: "assets/img/hero-clay.png", alt: "3D Clay Gugu desktop companion", badgeKey: "stage_badge_3d" },
    bean: { src: "assets/img/form-bean.png", alt: "3D Parametric Bean-Eyed Gugu", badgeKey: "stage_badge_bean" },
    "2d": { src: "assets/img/form-2d.png", alt: "Classic 2D Gugu sprite", badgeKey: "stage_badge_2d" }
  };

  const PAT_CLIPS = [
    "assets/audio/task_complete.mp3",
    "assets/audio/roll.mp3",
    "assets/audio/pomodoro_done.mp3"
  ];

  const state = {
    lang: "zh",
    os: "win",
    form: "clay",
    petActive: false,
    marqueePaused: false,
    release: JSON.parse(JSON.stringify(FALLBACK)),
    audio: null,
    activeSoundBtn: null,
    patIdx: 0
  };

  function detectLang() {
    const saved = localStorage.getItem("gugupet_lang");
    if (saved && I18N[saved]) return saved;
    const nav = (navigator.language || "en").toLowerCase();
    if (nav.startsWith("zh")) return "zh";
    if (nav.startsWith("ja")) return "ja";
    return "en";
  }

  function detectOs() {
    const ua = (navigator.userAgent || "").toLowerCase();
    const plat = (navigator.platform || "").toLowerCase();
    if (ua.includes("mac") || plat.includes("mac")) return "mac";
    if (ua.includes("linux") && !ua.includes("android")) return "linux";
    return "win";
  }

  function t(key) {
    return (I18N[state.lang] && I18N[state.lang][key]) || I18N.en[key] || key;
  }

  function refreshDynamicLabels() {
    const r = state.release;
    const ticket = document.getElementById("ticket-text");
    if (ticket) {
      ticket.textContent = t("ticket_fmt").replace("{stable}", r.stableTag).replace("{beta}", r.betaTag);
    }

    const badge = document.getElementById("stage-mode-badge");
    if (badge && PREVIEW_IMAGES[state.form]) {
      badge.textContent = t(PREVIEW_IMAGES[state.form].badgeKey);
    }

    const patPill = document.getElementById("hero-pat-pill");
    if (patPill) {
      patPill.textContent = state.form === "clay" ? t("stage_tip") : t("stage_tip_static");
    }

    const petLabel = document.getElementById("web-pet-label");
    const petToggle = document.getElementById("web-pet-toggle");
    const petTxt = state.petActive ? t("btn_recall_pet") : t("btn_release_pet");
    if (petLabel) petLabel.textContent = petTxt;
    if (petToggle) petToggle.setAttribute("aria-label", petTxt);

    const pauseBtn = document.getElementById("marquee-pause-btn");
    if (pauseBtn) {
      pauseBtn.textContent = state.marqueePaused ? t("btn_resume") : t("btn_pause");
    }

    updatePrimaryDownload();
  }

  function applyLanguage(lang) {
    state.lang = I18N[lang] ? lang : "en";
    localStorage.setItem("gugupet_lang", state.lang);
    document.documentElement.lang = t("htmlLang");
    document.title = t("title");

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const k = el.getAttribute("data-i18n");
      if (k) el.textContent = t(k);
    });

    document.querySelectorAll(".lang-btn").forEach((btn) => {
      btn.setAttribute("aria-pressed", btn.dataset.lang === state.lang ? "true" : "false");
    });

    refreshDynamicLabels();
  }

  function setOsTab(os) {
    state.os = os;
    document.querySelectorAll(".os-tab").forEach((tab) => {
      const active = tab.dataset.os === os;
      tab.classList.toggle("is-active", active);
      tab.setAttribute("aria-selected", active ? "true" : "false");
    });
    document.querySelectorAll(".os-panel").forEach((panel) => {
      const active = panel.dataset.panel === os;
      panel.classList.toggle("is-active", active);
      panel.hidden = !active;
    });
  }

  function updatePrimaryDownload() {
    const btn = document.getElementById("primary-download-btn");
    const lbl = document.getElementById("primary-download-label");
    const meta = document.getElementById("primary-download-meta");
    if (!btn || !lbl || !meta) return;

    const r = state.release;
    if (state.os === "mac") {
      btn.href = r.urls.macArm;
      lbl.textContent = t("cta_mac");
      meta.textContent = `Apple Silicon .dmg ${r.betaTag}`;
    } else if (state.os === "linux") {
      btn.href = r.urls.linuxAppImage;
      lbl.textContent = t("cta_linux");
      meta.textContent = `x64 AppImage ${r.betaTag}`;
    } else {
      btn.href = r.urls.winStable;
      lbl.textContent = t("cta_win");
      meta.textContent = `Windows x64 .zip ${r.stableTag}`;
    }
  }

  function applyReleaseLinks() {
    const r = state.release;
    const setHref = (id, url) => {
      const el = document.getElementById(id);
      if (el && url) el.href = url;
    };
    const setText = (id, text) => {
      const el = document.getElementById(id);
      if (el && text) el.textContent = text;
    };

    setText("win-stable-ver", r.stableTag);
    setText("win-beta-ver", r.betaTag);
    setText("mac-arm-ver", r.betaTag);
    setText("mac-x64-ver", r.betaTag);
    setText("linux-appimage-ver", r.betaTag);
    setText("linux-tar-ver", r.betaTag);

    setHref("dl-win-stable", r.urls.winStable);
    setHref("dl-win-sha", r.urls.winReleasePage);
    setHref("dl-mac-arm", r.urls.macArm);
    setHref("dl-mac-x64", r.urls.macX64);
    setHref("dl-linux-appimage", r.urls.linuxAppImage);
    setHref("dl-linux-tar", r.urls.linuxTar);

    const appImageFile = r.urls.linuxAppImage.split("/").pop() || `GuguPet-Linux-x64-${r.betaTag}.AppImage`;
    const cmdLinux = document.getElementById("cmd-linux");
    if (cmdLinux) cmdLinux.textContent = `chmod +x ${appImageFile} && ./${appImageFile}`;

    refreshDynamicLabels();
  }

  async function syncGithubReleases() {
    try {
      const res = await fetch(RELEASES_API, { headers: { Accept: "application/vnd.github+json" } });
      if (!res.ok) return;
      const releases = await res.json();
      if (!Array.isArray(releases)) return;

      const stable = releases.find((r) => !r.draft && !r.prerelease);
      const beta = releases.find((r) => !r.draft && r.prerelease && Array.isArray(r.assets) && r.assets.some((a) => a.name.endsWith(".dmg")));

      if (stable) {
        state.release.stableTag = stable.tag_name;
        state.release.urls.winReleasePage = stable.html_url;
        const winZip = (stable.assets || []).find((a) => /Windows-x64.*\.zip$/i.test(a.name));
        if (winZip) state.release.urls.winStable = winZip.browser_download_url;
      }

      const crossRel = (stable && (stable.assets || []).some((a) => a.name.endsWith(".dmg"))) ? stable : beta;
      if (crossRel) {
        state.release.betaTag = crossRel.tag_name;
        const assets = crossRel.assets || [];
        const macArm = assets.find((a) => /macOS-arm64.*\.dmg$/i.test(a.name));
        const macX64 = assets.find((a) => /macOS-x64.*\.dmg$/i.test(a.name));
        const linuxApp = assets.find((a) => /Linux-x64.*\.AppImage$/i.test(a.name));
        const linuxTar = assets.find((a) => /Linux-x64.*\.tar\.gz$/i.test(a.name));
        if (macArm) state.release.urls.macArm = macArm.browser_download_url;
        if (macX64) state.release.urls.macX64 = macX64.browser_download_url;
        if (linuxApp) state.release.urls.linuxAppImage = linuxApp.browser_download_url;
        if (linuxTar) state.release.urls.linuxTar = linuxTar.browser_download_url;
      }

      applyReleaseLinks();
    } catch {
      // Silently keep verified fallback links if offline or rate-limited
    }
  }

  function playClip(src, btn, labelText) {
    if (state.audio) {
      state.audio.pause();
      state.audio = null;
    }
    if (state.activeSoundBtn) {
      state.activeSoundBtn.classList.remove("is-playing");
      state.activeSoundBtn = null;
    }

    const audio = new Audio(src);
    audio.volume = 0.72;
    state.audio = audio;

    const status = document.getElementById("voice-status");
    if (btn) {
      btn.classList.add("is-playing");
      state.activeSoundBtn = btn;
    }
    if (status && labelText) {
      status.textContent = `${t("playing_prefix")}${labelText}`;
    }

    const clear = () => {
      if (state.activeSoundBtn === btn && btn) {
        btn.classList.remove("is-playing");
        state.activeSoundBtn = null;
      }
    };
    audio.addEventListener("ended", clear);
    audio.addEventListener("error", clear);
    audio.play().catch(clear);
  }

  function spawnPatBurst() {
    const layer = document.getElementById("burst-layer");
    if (!layer || window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    const words = ["GUGU!", "咕嘎♪", "PAT +1"];
    const chip = document.createElement("span");
    chip.className = "burst-chip";
    chip.style.left = `${38 + Math.random() * 24}%`;
    chip.style.top = "26%";
    chip.textContent = words[Math.floor(Math.random() * words.length)];
    layer.appendChild(chip);
    setTimeout(() => chip.remove(), 780);
  }

  function triggerPatFeedback() {
    const stickerBtn = document.getElementById("hero-sticker-btn");
    const patPill = document.getElementById("hero-pat-pill");
    if (stickerBtn) {
      stickerBtn.classList.add("is-bouncing");
      setTimeout(() => stickerBtn.classList.remove("is-bouncing"), 190);
    }
    spawnPatBurst();
    const clip = PAT_CLIPS[state.patIdx % PAT_CLIPS.length];
    state.patIdx++;
    playClip(clip, null, null);
    if (patPill) patPill.textContent = t("pat_tip");
  }

  function selectForm(key) {
    const cfg = PREVIEW_IMAGES[key];
    const heroImg = document.getElementById("hero-sticker-img");
    if (!cfg || !heroImg) return;
    state.form = key;
    heroImg.src = cfg.src;
    heroImg.alt = cfg.alt;

    document.querySelectorAll(".switch-pill").forEach((p) => {
      const active = p.dataset.preview === key;
      p.classList.toggle("is-active", active);
      p.setAttribute("aria-selected", active ? "true" : "false");
    });

    refreshDynamicLabels();
    window.dispatchEvent(new CustomEvent("gugu:form-change", { detail: { form: key } }));
  }

  function initInteractions() {
    document.querySelectorAll(".lang-btn").forEach((btn) => {
      btn.addEventListener("click", () => applyLanguage(btn.dataset.lang));
    });

    document.querySelectorAll(".switch-pill").forEach((pill) => {
      pill.addEventListener("click", () => selectForm(pill.dataset.preview));
    });

    // Clicking a form showcase card jumps up to preview it in the hero box
    document.querySelectorAll("[data-select-form]").forEach((card) => {
      card.addEventListener("click", () => {
        const key = card.getAttribute("data-select-form");
        if (!key) return;
        selectForm(key);
        document.getElementById("top")?.scrollIntoView({ behavior: "smooth" });
      });
    });

    document.getElementById("hero-sticker-btn")?.addEventListener("click", triggerPatFeedback);
    document.getElementById("hero-pat-pill")?.addEventListener("click", () => {
      window.dispatchEvent(new CustomEvent("gugu:pat-request"));
      triggerPatFeedback();
    });
    window.addEventListener("gugu:pat", triggerPatFeedback);
    window.addEventListener("gugu:pet-chirp", () => {
      const clip = PAT_CLIPS[state.patIdx % PAT_CLIPS.length];
      state.patIdx++;
      playClip(clip, null, null);
    });
    window.addEventListener("gugu:web-pet-state", (e) => {
      state.petActive = Boolean(e.detail?.active);
      refreshDynamicLabels();
    });

    // Marquee explicit pause toggle
    const marqueeBand = document.getElementById("marquee-band");
    const pauseBtn = document.getElementById("marquee-pause-btn");
    if (marqueeBand && pauseBtn) {
      pauseBtn.addEventListener("click", () => {
        state.marqueePaused = !state.marqueePaused;
        marqueeBand.classList.toggle("is-paused", state.marqueePaused);
        pauseBtn.setAttribute("aria-pressed", state.marqueePaused ? "true" : "false");
        refreshDynamicLabels();
      });
    }

    // Voice MPC pads
    document.querySelectorAll(".sound-pad").forEach((btn) => {
      btn.addEventListener("click", () => {
        const src = btn.dataset.audio;
        const title = btn.querySelector("strong")?.textContent || src;
        if (src) playClip(src, btn, title);
      });
    });

    // OS tabs & hero quick jump
    document.querySelectorAll(".os-tab").forEach((tab) => {
      tab.addEventListener("click", () => setOsTab(tab.dataset.os));
    });
    document.querySelectorAll("[data-jump-os]").forEach((link) => {
      link.addEventListener("click", () => {
        const os = link.getAttribute("data-jump-os");
        if (os) setOsTab(os);
      });
    });

    // Anti-casual-rip guard on Gugu images, 3D stage & web-pet
    const protectedSel = "img, canvas, #hero-stage, .form-card-stage, .expr-tile, .web-pet-buddy";
    document.addEventListener("contextmenu", (e) => {
      if (e.target instanceof Element && e.target.closest(protectedSel)) {
        e.preventDefault();
      }
    });
    document.addEventListener("dragstart", (e) => {
      if (e.target instanceof Element && e.target.closest(protectedSel)) {
        e.preventDefault();
      }
    });

    // Copy terminal commands
    document.querySelectorAll(".copy-btn").forEach((btn) => {
      btn.addEventListener("click", async () => {
        const targetId = btn.dataset.copy;
        const codeEl = targetId ? document.getElementById(targetId) : null;
        if (!codeEl) return;
        try {
          await navigator.clipboard.writeText(codeEl.textContent.trim());
          btn.textContent = t("btn_copied");
          setTimeout(() => { btn.textContent = t("btn_copy"); }, 1800);
        } catch {
          const range = document.createRange();
          range.selectNodeContents(codeEl);
          const sel = window.getSelection();
          sel?.removeAllRanges();
          sel?.addRange(range);
        }
      });
    });
  }

  document.addEventListener("DOMContentLoaded", () => {
    state.os = detectOs();
    initInteractions();
    applyReleaseLinks();
    setOsTab(state.os);
    applyLanguage(detectLang());
    syncGithubReleases();
  });
})();
