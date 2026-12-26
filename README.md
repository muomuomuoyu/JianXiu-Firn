# 《剑修》藏经阁暴雪系统 · Firn

这里是面向云端开发的 Unity HDRP 积雪系统源码快照。包括建筑积雪与接触重建、MPM 雪体动力学、植被与天气代码，以及两版实机对照。当前工作目录为 [R16-08/R08_14_Firn](R16-08/R08_14_Firn)。

**让 Codex 接手**　将[完整中文提示词](CLOUD_PROMPT.md)交给云端，或在已连接本仓库的任务中直接发送下方文字。

> 请阅读仓库根目录的 CLOUD_PROMPT.md 并执行里面的开发任务。先复算实拍基线，再定位原因、改代码和补测试。用中文报告实际结果、未验证项及可带回本机的 Git 变更。

## 快速验证

在已检出的仓库根目录运行以下命令。Python 3.9 及以上即可，不需要 Unity、GPU、第三方 Python 包或网络。

```bash
python3 verify.py --all
```

首次检出应看到 `SHA256 OK` 和 `OBSERVATIONS OK`。前者校验交接快照，后者复算历史实拍。开发后改用 `python3 verify.py` 复查对照数据，并为改动编写独立测试。实拍基线不会随代码修改而改变。

| 原生 2560 × 1105 实拍 | 上一版 | 当前 |
|---|---:|---:|
| 整栋初雪翘角最大转角 | [8.488°](R16-08/R08_14_Firn/bench/driftBase/jx-hall-edge-first-edge.png) | [8.484°](R16-08/R08_14_Firn/quick/jx-hall-edge-first-edge.png) |
| 局部初雪翘角最大转角 | [8.086°](R16-08/R08_14_Firn/bench/driftBase/jx-liveprobe-edge-first-edge.png) | [7.962°](R16-08/R08_14_Firn/quick/jx-liveprobe-edge-first-edge.png) |
| 整栋初雪滴水最大转角 | [7.909°](R16-08/R08_14_Firn/bench/driftBase/jx-hall-edge-first-drip.png) | [7.470°](R16-08/R08_14_Firn/quick/jx-hall-edge-first-drip.png) |
| 中雪石栏窄带深色像素 | [53](R16-08/R08_14_Firn/bench/driftBase/jx-hall-steps-steady-steps.png) | [19](R16-08/R08_14_Firn/quick/jx-hall-steps-steady-steps.png) |
| 针尖运动补偿亮度差 | 5.0480 | 4.8749 |
| 针尖同机位返回亮度差 | 6.2287 | 6.0086 |

[针尖去程起点](R16-08/R08_14_Firn/bench/motion/current-0.png) · [回程终点](R16-08/R08_14_Firn/bench/motion/current-24.png) · [深雪全景](R16-08/R08_14_Firn/quick/jx-hall-steps-deep-wide.png) · [样本索引](observations/index.json)

整栋翘角改善很小，针尖仍有闪烁，栏侧尚有暗边。当前版本完成了整栋固定库存回放及封闭接触模拟，**尚未通过整栋与实时天气同步运行的验收**。上一版的 473 步联测单独记录。

## 从代码进入

| 目标 | 入口 |
|---|---|
| 雪面、翘角与石栏 | [SnowSolid.compute](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/SnowSolid.compute) · [SnowSolid.cs](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/SnowSolid.cs) |
| 储雪输运与动力学 | [BuildingTransport.cs](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/BuildingTransport.cs) · [SnowMPM.cs](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/SnowMPM.cs) · [SnowMPM.compute](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/SnowMPM.compute) |
| 近景针叶与气流 | [NeedleGeometry.hlsl](R16-08/R08_14_Firn/Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/NeedleGeometry.hlsl) · [NeedleGeometry.cs](R16-08/R08_14_Firn/Lab/Assets/R16/NeedleGeometry.cs) · [StormAir.cs](R16-08/R08_14_Firn/Lab/Assets/R16/StormAir.cs) |
| 局部与整栋差异 | [SnowCore14.cs](R16-08/R08_14_Firn/Lab/Assets/R16/SnowCore14.cs) · [上版源码片段](R16-08/R08_14_Firn/bench/driftBase) |
| 验收与操作边界 | [技术交接](HANDOFF.md) · [实测报告](R16-08/R08_14_Firn/藏经阁雪缘与针叶实测.md) · [开发约定](AGENTS.md) |

## 公开范围

可直接检出源码、着色器、脚本、渲染配置、11 张 PNG、两版像素样本和测量记录。该仓库省略了原始美术网格与地形、完整贴图与音频、气象库存、大型重放数据、本机标识、清理清单和工具缓存。不要用 Unity 直接导入此快照。Windows 原生复测使用本机保留的完整工作副本。云端只需回传有改动的文件或补丁。

`FILES.json` 记录初始交接快照中各文件的 SHA-256 与字节数，清单自身除外。换行以原始字节为准。历史脚本有本机路径保护，不能作为云端启动器批量执行。
