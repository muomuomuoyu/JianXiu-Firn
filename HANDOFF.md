# 当前版本与复现边界

## 版本和证据

**范围说明**　公开仓库仅含源码、选取的工程配置及离线对照资料。下表标注本机路径，便于追踪数据流。`quick`、`bench/driftBase` 和 `bench/motion` 仅保留部分原图。`firCrest`、`firDrift`、SnowCore、Flow 和 Joint 的运行目录均在本机，表中提及的 FULL 指本机完整交接包。

公开仓库中的 `R16-08/R08_14_Firn` 下文记为 Firn。它是本次实际开发的独立工作区。早期计划中的 SnowCore 现在提供共享输入，不能当作最新源码继续开发。没有授权把改动写进正式工程或已验收工作区。

| 位置 | 用途和限制 |
|---|---|
| Firn/Lab | 当前 Unity 6000.3.24f1 工程，HDRP 17.3.0，Windows DX11，原机 RTX 4060 Laptop GPU |
| Firn/quick | 当前固定输入局部和整栋实拍。jx-hall 是整栋，jx-liveprobe 和 jx-zlook 是局部瓦口，jx-apron 是局部台阶 |
| Firn/bench/driftBase | 相同机位上一版图片和有变化的源码片段。不能单独当 Unity 工程打开 |
| Firn/bench/motion | 当前单树镜头往返。帧号 0、2、4、6、8、10、14、16、18、20、22、24，0 和 24 是同一机位 |
| Firn/firCrest | 上一版通过的 473 步天气、八个时刻和 84 张实拍。当前版没有新的完整联跑 |
| Firn/firDrift | 完整包中为空。仅为本版将来成功的联跑预留，不能复制上版冒充 |
| R16-08/R08_14_SnowCore | 共享 Gallery.bin 系列、局部承雪网格、树木和气象输入，供 FULL 重放 |
| R16-08/R08_14_Flow/jxLive | 固定对照使用的历史天气输入。与 firCrest 快照属于不同实验 |
| R16-08/R08_14_Joint | 仅保留预检需要的历史计时和内存证据 |

完整包三页查看器在 Firn 下，直接打开“局部实拍与针叶往返.html”“整栋固定库存.html”和“整栋雪面回放.html”。第三页为上一版。两个包都保留原始实测报告及部分试验日志。日志摘录仅用于核对结果与脚本预检，不含许可服务日志。保留的辅助脚本中有早期探索代码，可能依赖已退役目录。只按下方入口复现当前实验。

## 推荐排查顺序

1. 在 `Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/SnowSolid.compute` 搜索 `fanSeat14`、`fanSpill14`、`fuseVolume14`、`ApplyCrest14`、`CrestFrame14`。供雪端、末端和下游应使用同一份通量，保持湿雪双向连通，严禁跨越真空隙。此处改变重建厚度，尚未把该分流写回气象库存。对照 `SnowSolid.cs` 的几何发布和 `Lab/Assets/R16/SnowCore14.cs` 的局部、整栋加载与相机分支，先单独分离几何、遮挡、法线和抗锯齿。不要把某个观察节点当成修复条件。
2. 针叶从同目录 `NeedleGeometry.hlsl` 及 `Lab/Assets/R16/NeedleGeometry.cs`、`StormAir.cs`、`ForestFall.cs` 追踪。已有折面、针根材质坐标和渐薄截面透光处理。加大历史权重曾让返程更差。观察 `bench/drift-tip.json` 和 `bench/drift-detail.json`，避免降低高频细节来换指标。
3. 台阶看 `wetShoulderPath14`、`inclinedBed14` 和 `surfaceAt14`。上次调整了湿雪光程，未更改该区域真实雪深。用 `drift_diffusion.py` 的 43 对局部测点区分光学与几何。绿色通道低于 150 的像素包含真实阴影，清零不等于成功。
4. 雪体动力学从 `Lab/Assets/JianXiuSnow/SnowMPM.cs`、`BuildingTransport.cs`、`ContactTrial14.cs` 和 `ContinuousSnow` 中的 `SnowMPM.compute`、`MaterialState14.hlsl`、`ConnectedSnow.hlsl`、`MeshClimate.compute` 开始。每个物理步读回 4 字节计数会同步等待。注意双缓冲扩容、历史页映射、空中粒子物理与逻辑索引、稠密回退以及分支切换。用 `bench/curve-grid.json` 查看 570,533 个 MPM 接收点的层数。闭合试验有 7,746,300 个储雪点和 917,424 对连接，逐点回读最大差 0.1856 毫米，2 点超过 0.1 毫米。两布局数值并非逐位相同。
5. 完整联跑的最低预检值为 13,458 MiB 可提交内存，最近一次最多 9,374 MiB。不可关闭保护绕过预检。上版同步峰值 7,782 MiB，本版仅测得固定库存整栋 5,655 MiB、第二次封闭接触模拟 3,998 MiB。口径不同，不能用两者差值表示优化量。

## 公开仓库离线基线

`observations/index.json` 标明每份输入的源 PNG 哈希、帧号、测量区域和样本哈希。数据是原图按行读取的 8 位绿色通道，未调色、重采样或补帧。公开版附 11 张原图，针叶其余帧的测量区域也已保留。使用 `verify.py` 比较下表。角度以 128 阈值和 1 像素高斯尺度测量，不能替代多阈值检查。

| 指标 | 上一版 | 当前 |
|---|---:|---:|
| 初雪局部正面最大转角 | 8.086° | 7.962° |
| 初雪整栋正面最大转角 | 8.488° | 8.484° |
| 初雪整栋滴水最大转角 | 7.909° | 7.470° |
| 整栋中雪石栏窄带深色像素数 | 53 | 19 |
| 针尖运动补偿亮度差 | 5.0480 | 4.8749 |
| 针尖同机位返回亮度差 | 6.2287 | 6.0086 |

## Windows 原生短测

以下命令仅供本机完整工程在独立目录中执行。请勿在公开版运行这些命令。先保存当前基线，脚本会覆盖 quick 和 bench 中的同名结果。不要同时启动多个 Unity。原机通过工作区 XPM 运行。异机需核对 Unity 版本、HDRP 包、显卡驱动、许可证和 `full14.py`、`jx_focus.py`、`frost_compile.py` 内的编辑器路径。包中未附带这些软件。使用带 NumPy、SciPy、Pillow 的 Python 环境。先让 Unity 生成 Library 后退出，确保没有 UnityLockfile。不要手动清除活跃锁。以下命令在 Firn 目录运行。

```text
python jx_focus.py mpmLive14 first deep --eave-only --shared --timber --oblique-check --fixed --brief
python jx_focus.py mpmLive14 first steady deep settled --apron --shared --timber --fixed --brief
python drift_pixels.py
python drift_trace.py
python jx_twig.py --tree-only --motion --current-only --trace --brief
python drift_tip.py
python drift_detail.py
python jx_focus.py mpmLive14 first steady deep --fixed --court --contour-hall --shared --timber --brief
python drift_hall.py
```

两种布局依次跑同一库存。后一条命令需要前一条写入的临时对照。

```text
python curve_closed.py --dense --compare
python curve_closed.py --compare
```

若有充足可提交内存和磁盘空间，可执行一次完整天气短测。ZIP 不保留 NTFS 压缩属性。先检查 Firn 下的 firDrift 是独立、空的 NTFS 压缩目录，必要时仅为该空目录启用压缩。禁止覆盖已通过库存。正常预检阻止启动时记录余量，保留原检查。只有收到完整日志并核实 473 步、八个库存和 84 张实拍后才可报告通过。

```text
python jx_live.py --stream --measured --timber --isolated --fir --drift --short-wait
python relay_check.py firDrift
```

## 回传格式

用相对路径打包实际变更和新增测试。根路径从 `R16-08/R08_14_Firn/` 开始。清单说明原文件哈希、变更原因、新文件和删除项，删除项单独列给本机审核。说明哪些实验实跑、哪些只有预测以及如何恢复。不得把原始 PNG 或报告中的旧数值改成新结果。