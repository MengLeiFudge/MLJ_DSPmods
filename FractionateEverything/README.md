![Fractionate Everything](https://s2.loli.net/2024/04/08/LtlNkxZD4jmdbFX.jpg)

> “走自己的路，不要随波逐流。” —— 重氢
> "Don't just follow the path. Make your own trail." - Deuterium

# 万物分馏 Fractionate Everything

万物分馏是一条需要探索、解析和供养的古文明生命工业路线。从母星遗迹和基础矿物复制起步，逐步建立珍奇催化、生命塔培育、原胚繁育与循环转化产线，最终建设分馏丰碑。

Fractionate Everything is a living-industry progression built around exploration, sample analysis and sustained automation. Begin with a relic on your home world, then develop five specialized fractionators and a galaxy-wide subspace inventory.

默认构建中 TowerFactory 为必需前置，BigTower 可选；使用模组管理器安装会一并安装 TowerFactory 的依赖。FE交互站支持塔厂生产及扩展槽位，槽位数量和分页沿用 TowerFactory / BigTower 的设置。

The default build requires TowerFactory. BigTower is optional. Installing through a mod manager also installs TowerFactory's dependencies. FE interaction stations support tower production and expanded slots, using the slot count and paging settings supplied by these mods.

### 纯单机内测 Standalone testing

先构建同级目录的 DSPCore，再在本仓库根目录运行 `MSBuild.exe MLJ_DSPmods.sln /t:Build /p:Configuration=Debug /p:Standalone=true`。单机版和默认版都输出到 `FractionateEverything/bin/Debug`。单机版只需 BepInEx、DSPCore 主插件与预加载器、FE 主 DLL 与资源 DLL。联机请去掉 `/p:Standalone=true` 重新构建，并安装清单中的依赖。

Build DSPCore in the sibling checkout, then run the command above from this repository. The standalone build uses only BepInEx, the DSPCore plugin and preloader, and both FE DLLs. Both builds share the same output directory. For multiplayer, rebuild without `/p:Standalone=true` and install the manifest dependencies.

## 存档兼容 Save Compatibility

FE 2.2 存档可以载入并迁移有当前对应物的物品、建筑与配方引用，已移除内容会清理；FE 研究、探索、亚空间与成长进度按当前规则开始。载入后会提示：3.0变化较大，建议新建存档体验完整流程。
历史 3.0 存档允许继续载入，逐块恢复仍可读取的数据。未知或无法读取的数据会跳过，其他可用进度保留；部分进度可能丢失，具体原因写入日志。

FE 2.2 saves can be loaded, with supported item, building and recipe references migrated and retired content removed. FE research, exploration, subspace and progression start under the current rules. After loading, a notice recommends starting a new save to experience the full 3.0 progression.
Earlier FE 3.0 saves can also be loaded. Readable data is restored block by block; unknown or unreadable data is skipped while other usable progress is retained. Some progress may be lost, with details recorded in the log.

## 从哪里开始 Getting Started

开局的G手册会出现“神秘信号？”。首遗物位于出生点所在半球，并避开黑雾基地。屏幕只显示一条信号强度条，感应范围按星球半径调整；在大星球上远处也能感知。地面行走和低空悬浮都能接近，实际进入范围才会回收。关键信号的结果会打开确认弹窗。首遗物提供：

- 基础矿物塔4座、基础解析塔2座及其制造配方。
- 分馏亚空间和主面板访问。

普通矿物复制在回收首遗物且完成电磁矩阵科技后自动恢复，无需另行解析样本。首次实际生产电磁矩阵后，主线补给地点会带来高级交互塔2座、原胚60个和源点30份，并开放高级塔培育。先给高级塔供养矩阵，再送入原胚。

The starting relic appears in the birth hemisphere, away from dark-fog bases. Recover it for four Basic Mineral Towers, two Basic Analysis Towers and access to subspace. Movement and logistics upgrades remain part of your own research. Producing the first Electromagnetic Matrix opens the story supply of living towers, embryos and Memory.

## 五种塔 Five Fractionators

| 塔型 | 用途 |
| --- | --- |
| 基础矿物塔 / Basic Mineral | 自动匹配已解锁的普通矿物配方，成功时复制同种资源，产量随矿物利用成长 |
| 基础解析塔 / Basic Analysis | 解析已知线索的样本，成功返还、损毁消耗；处理矩阵扩容、源点恢复与献祭 |
| 高级矿物塔 / Advanced Mineral | 使用普通矿物与珍奇催化剂增殖资源 |
| 高级交互塔 / Advanced Interaction | 培育高级塔，以塔体模板繁育原胚 |
| 高级转化塔 / Advanced Conversion | 在同系列设备、燃料或黑雾材料中随机转化，并制造丰碑构件 |

基础塔独立制造、接入电网，正面接口还能上传到亚空间。每座高级塔在窗口选择一张已解锁配方，使用矩阵作为营养。产物和流动物都按当前集装规格整堆输出；不足一堆的余料保留，可手动取出。混带和共用回环由玩家自行设计。

所有已注册的矩阵（包括黑雾及模组矩阵）都能供养生命塔，价值越高，每件营养越多、处理越快。工作和待机都会消耗营养；断粮损失耐久，充分供养可恢复，完成休眠保护后断粮只会停机。无人机不能维修生命塔，主动拆除返还缓存，损毁丢失缓存。基础输入按20堆、高级主料及辅料按40堆、流出及产物按5堆设置接收阈值；达到阈值才停收，本次完整货物或批次允许越过。

Basic towers use electricity. Advanced towers consume any supported matrix as nutrition, including Dark Fog matrices. Dismantling returns cached items; destruction does not. Buffers use admission thresholds: a complete incoming stack or reaction batch may exceed a threshold before further processing stops.

## 研究与源点 Research and Memory

配方按塔型列出当前世界可用的完整目录，未发现内容匿名显示，已知线索显示样本及共享解析进度，解锁后保留并展示详情。稀有配方须先取得线索；同一样本共享进度，完成时从已有未完成线索中取得一项。定向解析能力允许指定已有线索的结果。成功解析推进进度并从正面返还同件样本，只有损毁消耗样本；未处理部分从侧面回流，循环产线要接回两种输出。普通矿物复制与塔体培育随矩阵资格开放；反向繁育和源点重构属于传说配方，由高级遗迹残页或完整分钟献祭恢复。

源点每个矩阵阶段恢复一次成长科技资格，随后仍需用矩阵逐项研究。成长科技的科研工作量参考原版同矩阵阶段升级，矩阵成本单独计算；未显现科技不能加入研究队列。物流科技则在原版物流资格之后，通过回收远古接口恢复。

同种高级塔亚空间库存首次达到1000，会保留对应特质的探索资格；首次千塔还会出现献祭主线。回收后，解析塔在没有该塔待解析线索时才献祭塔体：每次经过处理8%，被处理件数以2%概率产源点。

献祭已开放且当前可恢复阶段全部完成后，可继续向解析塔投入源点。本完整分钟的投入提高下一分钟三类高级塔的成功率：相对增益为 `min(75%, 5%×floor(sqrt(M)))`，M是本分钟实际献祭的源点。增益每分钟替换，不永久累积；源点生产变体独立消耗，不会被自动截流。

Common recipes follow matrix qualifications; rare recipes need clues and shared sample analysis; legendary recipes come from ancient pages or Memory offerings. Successful sample analysis returns the same item at the front, while only destruction consumes it. Connect both outputs if you want a continuous loop. Memory restores growth qualifications once per matrix stage, then supplies a temporary bonus during the next complete minute once offerings are available.

## 遗迹与广播 Exploration

静默遗迹的初始位置和质量按星图确定，回收后不刷新。母星默认2处，出生星系其他岩石星每颗6处，其他星系每颗3处，气巨1处。残片可以升级既有地点的质量并累积奖励，不改变坐标。

新的高质量广播可带航迹、战斗、生产、样本解析或供养挑战，全档最多同时两项。航迹需依次经过节点，持续偏离会重置；生产统计激活后目标星球的真实产出，已有合格机器也可使用，旧库存不计入。解析和供养可回工厂完成。战斗或生产可在现场改走航迹，原进度清零。完成后领取该地点的源点奖励。

High-quality broadcasts can ask for a route, ground combat, production, sample analysis or feeding. Up to two challenges can remain active. Production counts new output after activation, including output from existing qualifying machines; stored items do not count. Analysis and feeding can be completed back at your factory. Combat and production can be replaced by a route at the site, resetting progress.

普通静默地点在近距离发现前隐藏，进入180米感知范围后永久记录；新广播直接公开位置。后续主线和已发现地点可从任务页“标注位置”，也可点击左侧信号栏开启指引，不会自动移动。主线独立显示，普通地点按三个质量等级各共用一槽；固定同槽其他地点只替换该槽。首遗物只有强度条，不公开精确坐标。

新地点以实际到访、已建工厂为依据展开。普通广播每20游戏分钟检查一次，全档未回收动态普通点少于2才补充，同星球至少间隔10分钟；回收不会立即补点。残片优先升级已发现未回收普通地点，其次升级既有广播，均不存在时才尝试新增。质量达到最高后仍可累积源点奖励。遗迹测绘能力会公开已登陆星球的普通静默点。

普通遗迹18米、关键地点30米为水平回收范围，空间距离同时计入悬空点位的高度，步行和默认悬浮都能触发。信号条满格不代替实际到达。奖励与地点记录不会在读档或查看时重抽。

普通地点必给源点，奖励随矩阵阶段和地点质量提高；质量较高的地点还可恢复残页或提供线索与补给。黑雾击杀可掉落残片，首次矩阵生产后还可掉落原胚。把残片送入解析塔可逐步强化既有目的地，减少为零散奖励反复跑图。战斗不是主线门槛。

The first relic uses an anonymous signal bar. Later story destinations have their own HUD slot; ordinary sites share one slot per quality tier. Marking a site changes only its slot. Discovered locations remain recorded, and new broadcasts reveal their locations directly. Fragments upgrade existing unrecovered sites and accumulate rewards, creating a new destination only when no eligible site exists. Guidance never moves Icarus automatically.

## 亚空间与成长 Subspace and Progression

亚空间是跨星球共享库存，每种物品独立计容量，物品价值只有一套。仓储页悬停物品可查看库存和容量。手动上传、整理与地面回收允许超存实体；基础塔与交互站无限上传的超额物料折为永久扩容积累，不能兑回物品。有限上传同时受容量和上传目标约束，满即停；探索奖励允许超容。

自动整理或单击玩家背包的排序按钮时，先按原版整理并回填中键锁定格，再把普通格中的余量补进左侧物流栏。玩家实际双击背包排序按钮，才会在这两步完成后将剩余普通格物品上传亚空间。物流补充和上传均保留锁定格物品；箱子及其他仓储即使双击整理也不会上传。与 Delivery Slots Tweaks 同用时，玩家背包的整理转移统一由 FE 处理。

Auto-sorting or clicking the player inventory sort button first runs vanilla sorting, including refilling filtered slots, then moves items from unfiltered slots into matching logistics slots. Physically double-clicking that button uploads the remaining items from unfiltered slots to the Fractionation Subspace afterward. These transfers preserve filtered-slot contents. Sorting chests or other storage never uploads their contents, including on a double-click. FE handles player-inventory sorting transfers when Delivery Slots Tweaks is installed.

向已供电的基础解析塔持续投入主线矩阵即可永久扩容。各档同时工作、独立累积，效果各不相同，积累越多边际增长越慢；多塔共享同档供料，停供不缩水。仓储页固定矩阵图标分别显示“生效中”，问号说明并行关系，不公开增长倍率或速率。

手动存取和基础塔正面上传无额外耗能。FE行星/星际物流交互站每槽右上选择关闭上传、有限上传或无限上传，右下独立开关下载；新槽默认有限上传并开启下载。左侧原版物流供需独立，保留阈值、增产点、蓝图与复制粘贴。电量只在本轮有实际存取需求的槽位间均分一次，按实际搬运量扣除，未用部分留到下轮。

亚空间能效在红、黄、紫、绿阶段将单件存取耗电降到基础值的70%、45%、30%、20%，绿糖封顶。第二页另有“交互站电力”：上述四阶段分别增加基础充电功率与储能的10%、20%、30%、40%，累计达到2倍；白糖每级再加基础值的10%。仅影响FE两种交互站，提高上限不会自动补电。

Each FE interaction-station slot controls upload and download separately; new slots default to limited upload and download enabled. Only slots with actual transfer requests share the energy budget, once per cycle. Transfer efficiency stops at 20% of base energy. The separate station-power chain adds charging power and storage capacity: 10%, 20%, 30% and 40% of base values before white matrices, then another 10% of base per white upgrade. Added capacity does not refill stored energy.

亚空间负责库存，生产由玩家自己搭产线或配置塔厂。FE不再提供下单、装配队列和供工时节点。

塔厂由玩家配置：第一格放机器并设为原版仓储，第二格指定产品，其余格指定原料。FE交互站可将机器格关闭上传和下载、产品格开启上传并关闭下载、原料格关闭上传并开启下载；不自动替玩家改槽位或工艺。FE生命分馏塔须实体建造并供养，不能放在机器格代替原版分馏塔运行。

Configure tower factories yourself: machine in slot 1 with vanilla storage mode, product in slot 2, ingredients in the remaining slots. For FE stations, disable both subspace directions for the machine, upload products only, and download ingredients only. FE does not change these settings or choose processes for you. FE fractionators require their own placed buildings and cannot act as vanilla fractionators inside a tower factory.

联机取物先由主机划拨额度，客户端建造与机甲制造预检查会自动请求缺口；首次申请有一次网络往返，确认后可直接使用亚空间材料，不必先转入背包。手动提取仍遵循取到手中或背包的设置，未用额度自动返还共享库存。

Subspace stores materials; players build production lines or configure tower factories. FE no longer provides orders, assembly queues or powered assembly nodes. Multiplayer withdrawals use host-granted material allowances; construction and replicator checks request them automatically. The first request needs a network round trip, without requiring backpack space. Unused allowances return to shared storage.

FE分馏塔从1层开始，随运输站集装物流三项科技逐级达到2、3、4层。紫糖两级依次提升至6、8层，绿糖三级依次提升至12、16、20层。从首级六层起，集装机、白爪输入与输出、物流塔与物流交互站、分馏塔两种输出统一成长。首级需要3315集装分拣器改良、3803运输站集装物流及信息矩阵科技，双向运输仍单独研究。3311～3315、3801～3803使用黄糖阶段费用；FE成长材料读取当前科技树的阶段组合。普通生产配方从6层起按4/堆叠层数缩短耗时并向上取整到整帧，丰碑继续加速，实际堆叠保持20层上限。

一次性能力按适合的矩阵阶段排列在科技第二页底部，包括遗迹测绘、定向解析、休眠保护、终极仓储和丰碑工业突破。任务组合回收、解析、培育、繁育、转化、供养和物流生产等实际行为；达到阶段与任务条件后科技自动完成，无需再次科研。在“任务 / 文明寻踪”查看条件与进度。

Each item has its own capacity. Manual deposits may exceed it; excess automatic deliveries from basic towers and unlimited-upload stations irreversibly contribute to expansion. Limited uploads stop at the lower of capacity and their target. All supplied science-matrix tiers expand storage independently and simultaneously. Icons show which tiers are active; hovering over an item still shows its inventory and capacity.

## 高级配方 Advanced Recipes

高级配方的投入、成功率和产出按具体配方查看。失败原料回流，催化剂按成功轮的消耗概率结算。常规转化按输入物品分别选方，每次成功只随机取得同系列的一种候选产物；可以向低级回收、同级返回或向高级转化，跨级越远越少见。精选系列包括传送带、燃料棒、制造台、熔炉、化工厂、采矿机和黑雾材料；普通科学矩阵不组成转化链。

单极磁石基础配方使用多种矿物及少量单极催化，不消耗源点。白糖阶段还有独立的源点简化变体；两条路线可以并存。

黑雾材料系列包含能量碎片、黑雾矩阵、物质重组器、硅基神经元、负熵奇点和核心素。没有黑雾战斗的存档可在亚空间页用已入库的实体元数据按1:1兑换能量碎片。多座高级塔可各选一张配方，配合混带回环与产物分流；是否共用回环由玩家决定，运行始终需要矩阵供养。

Each advanced tower selects one unlocked recipe. Standard conversions take one material type and randomly choose one result from its series on each success; distant upgrades are rarer. Players can connect several towers through a shared loop and extract selected products. Matrix nutrition remains a running cost. Dark Fog materials can start from energy shards exchanged 1:1 for stored physical metadata, so combat is optional.

## 分馏丰碑 Fractionation Monument

白糖阶段恢复丰碑配方。若当前世界的丰碑矩阵目录共有n种，每种帆的成功轮配方为“1对应矩阵＋n太阳帆→n对应丰碑帆”；建设火箭为“1实体元数据＋1小型运载火箭→1丰碑建设火箭”。基础成功率均为8%，矩阵营养另行供养。

丰碑是独立的星系级巨构，在戴森球编辑器中为无现存结构的星系规划为“分馏丰碑”（与普通戴森球及其他巨构互斥；安装更多巨构时自动并入其规划栏）。丰碑矩阵目录先使用已知大型模组的指定名单，例如排除创世之书仅用于合成的组合矩阵，再补充其他来源的矩阵；种类数不随解锁进度变化。丰碑星系内的电磁弹射器仅收发各类丰碑帆，火箭发射井仅收发丰碑建设火箭。丰碑帆吸附后成为永久球壳细胞，首次吸附时按剩余空间为各类帆保留等额配额。同一星系各类已吸附帆各一个组成一套，不跨星系配套；结晶产能还受专属火箭已建结构限制。

分馏丰碑星系内的射线接收站放置或切至物质合成时自动接收丰碑结晶，不再需要额外切换按钮。有效接收站共享全档结晶产能，增加接收站不会增加总预算。结晶送入解析塔必定用于永久加工成长，无损毁；第一级需要100件，后续基础费用按1.25的指数增长，再向上取整。加工等级不设上限，每级将奖励前的剩余制造时间乘0.95。拆除丰碑减少结晶产能，不撤回已取得的加工等级。

本存档矩阵生产峰值增长后，新增额度自动按1:1转为实体元数据并进入亚空间，不扣原版买断余额、不重复发放。在“管理 / 丰碑建设”查看结构、各类帆、有效套数、结晶产能、加工进度以及各矩阵峰值和累计已提取额度；取用物品在“管理 / 亚空间仓储”完成。其他星图的宇宙矩阵峰值增强结晶产能。

丰碑自身在通关奖励前的剩余制造时间达到50%即完成万物分馏，对应加工等级14；不计入堆叠等其他加速。通关奖励把额外速度加成翻倍：原速度倍率F变为`1＋2×(F−1)`，后续加工继续成长。仅加速有效普通生产配方，不改变科研、FE分馏反应或20层堆叠上限；一帧是引擎下限，不是通关要求。

Multiplayer peers must use the same FE build and `Monument/SailIdentities` mapping. Keep this configuration with your saves: existing matrix-to-ammunition IDs must not be reassigned. A mismatch is rejected when joining or loading.

The white-matrix stage opens monument construction. Designate an empty star system as a Fractionation Monument in the Dyson Sphere Editor (mutually exclusive with standard Dyson spheres and other megastructures; seamlessly integrated into MoreMegaStructure's planning sidebar when installed). With n matrix types in the final catalogue, one matrix plus n solar sails makes n matching monument sails. Known mod lists exclude composite-only matrices where appropriate; unknown matrix sources are added separately. Silos and ejectors in Monument systems handle monument rockets and sails only; sails become permanent shell cells with equal space reserved for each type. Complete sets are counted within each star system and limited by actual monument structures. Ray receivers in Monument systems automatically collect monument crystals and share the resulting crystal budget. Analyze crystals for permanent processing levels: the first costs 100, later costs grow by 25%, and each level multiplies remaining recipe time by 0.95. Levels have no gameplay cap. Reaching 50% before the completion bonus finishes FE and doubles only the extra speed component. One frame is not required.

## 操作 Controls

| 操作 | 默认按键 |
| --- | --- |
| 开关主面板 | Shift + F |
| 切换面板外壳 | Ctrl + Shift + F，面板打开时 |
| 重读教程 | G |

面板分为任务、配方、管理、资料、设置。默认文明寻踪，核心主线与能力任务在此查看，普通地点归遗迹探索；两页各自切换进行中与已完成。配方按塔型查看发现、解析与解锁状态。管理包含丰碑建设和亚空间仓储，资料包含使用指南、手记和消息记录，设置集中在一页。左侧分页目录、右侧详情，长文可滚动。G手册只在关键节点提供短篇故事，具体操作请看面板指南。中文物品名为“源点”“残片”。高级塔配方在塔窗口选择，窗口分别显示供养状态、缺料、流动输出堵塞和产物输出堵塞。

Keys can be changed in the game settings. The panel groups Tasks, Recipes, Management, Archives and Settings. Traces of Civilization contains the core story and ability tasks; Relic Exploration contains discovered sites. Both separate ongoing and completed records. Recipes are organized by tower type with discovery, analysis and unlock states. Management contains Monument Construction and Subspace Storage; the monument page also shows matrix production peaks and extracted metadata. Archives combine the guide, diary and messages, and all settings share one page.

## 联机与存档 Multiplayer and Saves

Nebula由主机结算研究、探索、交付、库存和高级塔，中途加入同步当前状态。客户端认领或交付时，主机按连接数据验证玩家位置、所在星球、回收距离和剩余需求；回收事实传给客户端，由各端使用自己的语言显示。客户端请使用传送带提取高级塔产物。

FE 3.x顶层存档版本固定为10，历史存档按具名数据块恢复可用进度。联机所有玩家必须使用相同FE版本。通关档案按独立世界计数；沙盒、用过一键解锁及没有资格记录的早期存档不能新增正式通关记录。

FE 3.x keeps top-level save version 10 and restores readable named blocks from earlier saves. Nebula is host-authoritative; all players must use the same FE version. Completion records count distinct worlds; sandbox saves, unlock-all saves and earlier saves without an eligibility record cannot add a completion.

## 安装 Installation

内测版需要配套的 DSPCore 主插件和预加载器，其余依赖见安装包清单。单机无需安装联机组件。联机时，主机和所有客户端都要安装 Nebula、它的依赖和 DSPCore.NebulaAdapter。读取旧档时请保留同名的 `.moddsv`，首次成功保存后会产生 `.dspcore`。之后复制存档时请一起保留它。

This private build requires the matching DSPCore plugin and preloader. See the manifest for other dependencies. Single-player requires no multiplayer components. For multiplayer, install Nebula, its dependencies and DSPCore.NebulaAdapter on the host and every client. Keep the matching .moddsv for legacy import and carry the .dspcore file alongside the game save after saving.

手动安装或更新时，请将发布包内的 `FractionateEverything.dll` 和 `FractionateEverything.Resource.dll` 一起放入同一插件目录。后者提供图标与多语言翻译，缺失时模组无法完整加载。旧 `fe` 图标包与 `FractionateEverything.Resources.dll` 已不再使用。

For manual installation or updates, place both `FractionateEverything.dll` and `FractionateEverything.Resource.dll` from the release package in the same plugin directory. The resource DLL supplies the icons and localization tables and is required. The old `fe` asset bundle and `FractionateEverything.Resources.dll` are no longer used.

与 DSPCalculator 一起使用时，计算器会跳过 FE 高级塔配方；普通配方照常计算，仅由高级塔生产的物品按外部输入处理。高级塔的实际产率请查看塔窗口。

When using DSPCalculator, FE advanced-tower recipes are excluded from calculations. Ordinary recipes remain available; items produced only by advanced towers are treated as external inputs. Check the tower window for actual production rates.

## 反馈 Feedback

报告问题时请附游戏版本、FE版本、模组列表、复现步骤和ErrorAnalyzer日志。

- [GitHub Issues](https://github.com/MengLeiFudge/MLJ_DSPmods/issues/new)
- [万物分馏反馈群](https://qm.qq.com/q/zzicz6j9zW)

For bug reports, include the game and FE versions, enabled mods, reproduction steps and the ErrorAnalyzer log.

## 致谢 Credits

- jinxOAO：FractionateUniverse启发了按功能区分分馏塔的最初方向。
- Awbugl：协助解决开发问题，部分加载与兼容路径参考Genesis Book。
- Starfi5h：协助处理复杂兼容与错误问题。
- soarqin：FE 2.0的UI组件基础来自其封装。
- L、飞鸿、聆汐及交流群玩家：长期提供游玩反馈、数值建议和错误报告。
- 所有使用和反馈万物分馏的玩家。

Special thanks to jinxOAO, Awbugl, Starfi5h, soarqin, L, 飞鸿, 聆汐, the community testers, and everyone who has played and reported issues.
