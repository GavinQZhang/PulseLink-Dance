![《青花瓷》原版 Unity 实机截图，右下挥动提示与五连击](gameplay-cover.png)

*原版《青花瓷》实机录像，第 50.90 秒。画面使用 Y-Bot，输入由程序模拟触控板。下方公开练习版使用几何舞者和节拍器。*

# PulseLink Dance · 单手跟跳

看舞者手腕上的金色标记。光圈收拢时，沿**屏幕上箭头的方向**划一下。你可以用触控板、鼠标或同一局域网里的 iPhone。命中会亮起反馈、累积连击，结束后显示成绩和估算活动消耗。

**Unity 6 / Windows · 24 关节 · 3 组节拍练习 · 9 张谱面**

A single-hand rhythm game for Unity. Follow the highlighted wrist with a trackpad or a phone. The public build uses a procedural dancer, a metronome and reproducible charts. No external song library or model weights are required.

## 直接试玩

**[下载单文件试玩版 play.html](https://github.com/GavinQZhang/PulseLink-Dance/raw/refs/heads/main/play.html)**，保存到电脑后双击，用浏览器打开即可。也可以从源码包根目录打开同名文件。无需安装 Unity、Python 或插件。

选择「初见」并点击开始。触控板单指划动、触屏滑动或按方向键都能玩。空格暂停，可换练习、重开或查看成绩。浏览器版以二维几何舞者演示同一组方向、时间窗和三档谱面。手机体感配对、三维舞台及活动消耗估算请使用 Unity 工程。

## 运行 Unity 版

1. 下载并解压 [仓库源码](https://github.com/GavinQZhang/PulseLink-Dance/archive/refs/heads/main.zip)，或用 Git 克隆。
2. 安装 Python 3.10+，在根目录运行以下两条命令。只依赖标准库，练习音频和动作会写在本机的 `SongLibrary/`。
   
   ```powershell
   python generate_practice.py
   python test_practice.py
   ```

3. 用 Unity **6000.3.27f1** 打开 `Unity/PulseLink`。打开 `Assets/Scenes/PulseLinkDance.unity`，点 Play，选择「触控板」和「初见」。
4. 单指向右、向上各练习一次。正式开始后无需点击，按 Esc 暂停并释放指针。想生成 Windows 版，请装好 Windows Build Support，在仓库根目录运行

   ```powershell
   .\Rebuild-Game.ps1
   & ".\Game\PulseLink Dance.exe" --trackpad
   ```

## 挑一组练习

| 练习 | 节拍 | 时长 | 适合练什么 |
|---|---:|---:|---|
| 初见 | 90 BPM | 32 秒 | 四个基本方向 |
| 环游 | 100 BPM | 28.8 秒 | 连续斜向和转向 |
| 棱镜 | 120 BPM | 24 秒 | 快速交替 |

每组从简单到困难依次有 **6 / 11 / 22** 个动作。更高难度保留低难度所有计分点。转身后也看屏幕方向，无需自行镜像。

| 判定 | 时间差 | 夹角 | 得分 |
|---|---:|---:|---:|
| Perfect | ≤ 150 ms | ≤ 25° | 1000 |
| Great | ≤ 220 ms | ≤ 40° | 750 |
| Good | ≤ 300 ms | **< 90°** | 400 |

同一次划动只计一次分。垂直、反向和静止输入不计分。暂停与练习不累计活动消耗，热量数字仅供游戏参考。

## 手机模式

在电脑上准备 Node.js 22+ 和 OpenSSL 3，先运行 `node Phone/bridge.mjs`，保持终端打开，再启动游戏选择 iPhone。手机和电脑需要处于同一可信局域网。扫码进入 Safari，按页面提示授权，竖握后依次向右、向上平移。浏览器控制器采用两次校准和短脉冲识别。

- 电脑端配对页使用 TCP 8792，手机 HTTPS 使用 8445。8793 只供本机游戏轮询。请勿映射到公网。
- 配对页支持为本机生成的局域网证书。仅在确认电脑、证书与网络可信时使用。信任本地根证书会影响设备的系统信任，测试结束请移除描述文件。保管好 `Phone/tls`、配对二维码与 `connection.json`。
- Android 保留 UDP v1 接收端，端口 19740。需自备兼容控制器，仓库未附 APK。
- 运行 `node --test Phone/motion.test.mjs` 检查传感器算法。模拟输入无法替代真机手感测试。

## 从哪里开始改

| 入口 | 用途 |
|---|---|
| [generate_practice.py](generate_practice.py) | 编辑方向序列、速度、动作 IK 与三档抽样 |
| [DanceChart.cs](Unity/PulseLink/Assets/PulseLink/Core/DanceChart.cs) | 谱面校验、分数和时间窗 |
| [DanceGame.cs](Unity/PulseLink/Assets/PulseLink/Runtime/DanceGame.cs) | 音频时钟、教学、暂停、重开与结算 |
| [EdgeRig.cs](Unity/PulseLink/Assets/PulseLink/Runtime/EdgeRig.cs) | 几何舞者的骨链、比例和材质 |
| [Phone](Phone) | 校准、姿态补偿、连接桥与测试 |
| [开发说明](DEVELOPMENT.md) | 数据格式、调试和验证 |

## 特别致谢 · EDGE

感谢 **Jonathan Tseng、Rodrigo Castellon 和 C. Karen Liu** 开源 [EDGE](https://github.com/Stanford-TML/EDGE)。原版 PulseLink Dance 使用 EDGE 官方权重从音乐生成三维舞蹈，并基于项目提供的 Y-Bot 骨架与蒙皮在 Unity 中播放。我们从舞者的手腕轨迹提取屏幕方向，做成能用触控板和手机跟跳的谱面。封面展示的就是这条流程的实机效果。

[论文《EDGE: Editable Dance Generation From Music》（CVPR 2023）](https://arxiv.org/abs/2211.10658) · [官方实现](https://github.com/Stanford-TML/EDGE) · [上游 MIT 许可](EDGE-MIT.txt)

Thanks to the EDGE authors for sharing their music-to-dance research and implementation. The public practice scenes run locally without EDGE inference or checkpoints.

## 公开版范围

这份源码使用原创练习动作和本地生成的节拍提示。私人曲库、数据集、训练权重、商业录音和第三方人物网格没有打包。游戏内上传歌曲暂未开放。请不要提交个人配对文件、录音或未获授权的素材。第三方组件及许可见 [NOTICES.md](NOTICES.md)。
