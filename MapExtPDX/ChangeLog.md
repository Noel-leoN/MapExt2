## v4.16.0 - Unreleased

### New

* **Crash Recorder:** A new switch in the Debug tab, off by default. If the game keeps closing without an error message, turn it on: it records what the game is doing, so that a crash can be traced to its cause. It takes effect immediately.

### Fixed

* **Wrongful bankruptcies (base game bug):** Companies pay for materials up front, but goods not yet loaded onto a truck did not count toward their value, so healthy companies could be treated as bankrupt and move out. They now stay; companies that are really losing money still close.
* **Duplicate orders (base game bug):** Shops and offices could order and pay for the same material again and again while an earlier order was still waiting for a truck. They now wait until a truck has been sent for it.

---

### 新增

* **闪退记录器：** “开发者选项”页新增的开关，默认关闭。游戏反复突然关闭、又没有报错时可以打开：它会记录游戏正在做什么，闪退后用来查找原因，开关后立即生效。

### 修复

* **企业误判破产（原版问题）：** 企业买原料先付款，货装上车之前不算资产，没亏损的企业此前可能因此被当成破产搬走；现已修复，真亏损的企业仍照常倒闭。
* **重复进货（原版问题）：** 商店和办公企业的订单还在等车时，此前可能对同一种原料反复下单、反复付款；现改为等货车派出后再进货。
