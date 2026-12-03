# TIA V21 ET 200SP 分布式 IO 配置参考

通过 `tia-portal` MCP 配置西门子 ET 200SP 分布式 IO（接口模块 + IO 模块 + 服务器模块）。

---

## 1. ET 200SP 结构（与 S7-1200 不同）

ET 200SP 是分布式 IO，通过 PROFINET 挂到主站。添加接口模块后，Device 下结构是：

```
ET200SP_1 (Device)
├── 机架_0 (Rack，IO 模块插这里)   ← 注意：中文名「机架_0」，不是 S7-1200 的 Rack_0
├── ET200SP_1 (接口模块 IM 的 DeviceItem)
└── BA 2xRJ45 (BusAdapter)
```

**关键区别**：ET 200SP 的机架路径是 `ET200SP_1/机架_0`（中文），S7-1200 是 `PLC_1/Rack_0`（英文）。

---

## 2. 接口模块（IM 155-6 PN）

| 类型 | MLFB | TypeIdentifier | IO 模块数 |
|---|---|---|---|
| IM 155-6 PN ST（标准） | 6ES7 155-6AU00-0BN0 | `OrderNumber:6ES7 155-6AU00-0BN0/V3.1` | 32 |
| IM 155-6 PN BA（基本） | 6ES7 155-6AR00-0AN0 | `.../V3.2` | 12 |
| IM 155-6 PN BA（基本+） | 6ES7 155-6AR01-0AN0 | `.../V6.3` | 16 |
| IM 155-6 PN HA（高可用） | 6DL1 155-6AU00-0PM0 | `.../V1.3` | 56 |

添加设备：`AddDevice(orderNumber, version, deviceName)`。

---

## 3. 槽位规律

机架_0 的可插入位置（`GetPlugLocations` 探测）：

- **slot 1-32**：IO 模块插槽
- **slot 300**：服务器模块（Server module，终结模块，站末端必须）

---

## 4. IO 模块清单（标准型 ST）

| 模块 | MLFB | TypeIdentifier |
|---|---|---|
| DI 8x24VDC ST | 6ES7 131-6BF00-0BA0 | `OrderNumber:6ES7 131-6BF00-0BA0/V1.0` |
| DQ 8x24VDC/0.5A ST | 6ES7 132-6BF00-0BA0 | `.../V1.0` |
| AI 4xI 2-/4-wire ST | 6ES7 134-6GD00-0BA1 | `.../V1.0` |
| AQ 2xU/I HS | 6ES7 135-6HB00-0DA1 | `.../V1.0` |

### 服务器模块

| 模块 | MLFB | TypeIdentifier |
|---|---|---|
| Server module | 6ES7 193-6PA00-0AA0 | `OrderNumber:6ES7 193-6PA00-0AA0/V1.0` |

---

## 5. MLFB 前缀规律（快速定位）

- DI = `6ES7 131-6xxx`
- DQ = `6ES7 132-6xxx`
- AI = `6ES7 134-6xxx`
- AQ = `6ES7 135-6xxx`
- 服务器模块 = `6ES7 193-6xxx`
- 接口模块 = `6ES7 155-6xxx`

---

## 6. 插入工作流（同 S7-1200）

1. `AddDevice` 添加接口模块（IM 155-6 PN ST）
2. `GetPlugLocations` 查机架_0 的插槽（路径 `ET200SP_1/机架_0`）—— 只用于**看**槽位，不代表插入时要把这个路径传进去
3. `AddIoModuleByTypeIdentifier` 交替插入 IO 模块，**`rackItemPath` 留空**
4. 最后插入服务器模块（`6ES7 193-6PA00-0AA0`）到 slot 300
5. `SaveProject`

> ⚠️ 第 3 步**不要**显式传 `rackItemPath="ET200SP_1/机架_0"`（本文件旧版这么写过）。显式传会绕过唯一的归属校验，机架名一写错就静默解析到别的设备的机架上，报错还不提这回事；留空时代码会带着 `Container.Name == deviceName` 校验自动探测，而 `机架_0` 就在探测名单里。详见 `pitfalls.md` 7.4。

> 说明：`AddIoModuleByTypeIdentifier` 用 `GetPlugLocations()` 探测真实槽位，对 ET 200SP（slot 1-32 + 300）同样有效，无需为 ET 200SP 单独改槽位逻辑。
