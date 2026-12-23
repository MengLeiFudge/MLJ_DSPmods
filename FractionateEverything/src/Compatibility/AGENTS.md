# Compatibility — 外部模组兼容

兼容层负责外部模组检测、专用补丁与Nebula传输，不拥有研究、探索、亚空间或高级塔业务状态。

## Structure

```
Compatibility/
├── CheckPlugins.cs     # 依赖声明、启用标记和启动说明
├── LegacySave/         # FE 2.2 原版持久容器物理引用转换
├── Mods/               # 每个外部模组的专用兼容
└── Nebula/             # packet、processor、主机快照和动作请求
```

## Detection

- `CheckPlugins.Check()` 在启动阶段一次性设置各兼容类 `Enable` 标记。
- 业务热路径读取标记，不重复查询 `Chainloader.PluginInfos`。
- 普通第三方兼容每个模组集中在一个文件；不要把 FE 专用规则写入外部模组或 qqbot。

## 存档边界

- 顶层保存版本固定为10；增删业务块与字段按 `DSPCore.SaveBlockFormat` 的标签和长度隔离。LegacyProtoMigration显式注册并只将格式1/2识别为2.2，转换原版容器中的物理引用。历史3.0不按顶层版本拒绝，恢复可读取的块，未知块跳过，失败块记录警告并隔离；不恢复废弃玩法或补偿旧进度。
- 2.2无当前对应物的实体由原版移除流程清理，不恢复旧原型与业务进度；外部模组兼容不受此存档边界影响。
- `LegacyProtoMigration` 的旧实体/预建筑清理必须等待组件及全局系统可用：完整读档在 `GameData.Import` 成功后的 postfix 统一移除，独立工厂导入在其读取完成后移除。不得在完整读档的 `PlanetFactory.Import` 中提前拆除，FactoryLocator 等拆除补丁会访问尚未创建的 `WarningSystem`。每次读档开始及异常退出都须清空待处理队列，不能将旧工厂引用或清理任务带入下一次读档。

## Nebula

- 主机统一结算研究、探索、亚空间与高级塔；客户端只提交受限请求并应用主机状态。解析塔的实物产出和基础塔正面上传由主机确认；文明快照只同步业务进度与库存，缺少每批传送带货物结果，客户端不得据此独立结算或取货。
- 文明快照包含 `Civilization` 和 `DataCenter`，并同步全局堆叠；不读写废弃的配方统计块。
- 高级塔快照包含多缓存、食物、营养和选定配方；主机每秒只广播变化实例与删除身份，玩家加入时补发全量。营养每帧消耗只在显示精度 0.1 变化或归零时置脏，避免增量退化为全量。客户端原位更新实例，全量才移除未出现的身份；状态字段复用存档序列，存档格式不因增量包改变。
- 探索认领与终极源点交付以`markId`标识目标；主机通过 DSPCore 核对远端玩家的连接状态、位置与星球。源点交付先确认主机已收到该玩家的机甲同步，客户端再暂扣物品。交付请求附带两个实体背包快照、取物顺序及已核销亚空间数量，通过`PlayerInventoryAccess`的统一执行器重放；确认前保护Inventory与DeliveryPackage，已返还亚空间写入回执，客户端只退实体差额。联机修订必须随请求及回执结构同步更新，磁盘version10不变。
- `ExplorationRecoveryPacket` 只传已经结算的点位类型、内容身份、物品/剧情编号、数量、质量与额外源点；客户端校验后按本端语言生成标题和正文，不依赖快照先到，不从提示包发物品。
- 定向解析只传样本/已知内容身份，由主机验证能力和候选；丰碑主机独占建设贡献与加工等级，细胞包传绝对进度，重放不得重复建造或发奖。
- `BuildingChangePacket` 类型 2 只表示高级塔稳定配方 ID；校验失败不得转发。
- 新 packet 字段和块名视为联机合同，修改时同时考虑旧客户端拒绝、版本一致性和中途加入。

## Mod Boundaries

- Genesis Book / Orbital Ring 可调整科技位置、原型语义和教程解析，但不改变五塔与成长真源。
- They Come From Void 兼容只处理外部模组接口；FE 自身 Frag/原胚掉落归 `Logic/Civilization/FragDropPatch.cs`。
- PackageLogistic、UXAssist 等只通过现有亚空间/背包边界接线，不直接写文明状态。
