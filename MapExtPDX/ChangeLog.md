## v4.16.0 - Unreleased

### Fixed

* **Wrongful bankruptcies (base game bug):** Companies pay for materials up front, but goods not yet loaded onto a truck did not count toward their value, so healthy companies could be treated as bankrupt and move out. They now stay; companies that are really losing money still close.
* **Duplicate orders (base game bug):** Shops and offices could order and pay for the same material again and again while an earlier order was still waiting for a truck. They now wait until a truck has been sent for it.

---

### 修复

* **企业误判破产（原版问题）：** 企业买原料先付款，货装上车之前不算资产，没亏损的企业此前可能因此被当成破产搬走；现已修复，真亏损的企业仍照常倒闭。
* **重复进货（原版问题）：** 商店和办公企业的订单还在等车时，此前可能对同一种原料反复下单、反复付款；现改为等货车派出后再进货。
