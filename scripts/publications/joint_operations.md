# Neo N3 运营指南

两份独立的 A4 运营手册面向一线客服、活动负责人和上线审批人员。中文书名为《Neo N3 的后量子时代账户系统》，副标题为“运营指南”。英文书名为 *Neo N3 Accounts in the Post-Quantum Era*，副标题为 *Operations Guide*。两版采用相同的九页顺序和案例，各自换行。第 2 页按问题提供七个跳转链接，各页有书签。封面使用仓库已有的 `scripts/templates/account-lattice.png`。

## 使用方法与证据

- 第 2 至 4 页说明如何介绍后量子签名、从传统地址迁入，以及如何区分自付、逐笔签名代付与在 Iara 生效后由赞助方批准的 Paymaster。按[账户服务](../../protocol/neps/nep-smartaccount.md)、[钱包互操作](../../protocol/neps/nep-smartaccount-client-interop.md)和[逐笔代付实测](../../docs/engineering/SPONSORED-PQ-OPENING.zh-CN.md)核对。给客服的话术须明确适用条件，不假设钱包提供可用入口。
- 第 5 页按[通用代付规则](../../docs/engineering/PAYMASTER-SCOPES.md)和[应用回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json)说明已有地址如何参与活动。名单计划允许 A 和 B 的指定操作，预算 18 GAS，共三笔，每地址最多两笔。A 第三次被拒后，B 仍可使用最后一笔。提出申请和成功占用次数要分开核对。按地址计次不能推断参加人数。明确转调、加载脚本及擅自改为自付的处理方式。
- 第 6 页是另一条本地链的开户案例。按[代付提案](../../protocol/neps/nep-smartaccount-paymaster.md)和[开户回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER.json)核算。计划创建参数见[本地测试](../../tests/localchain/neo-express-paymaster.active.cjs)。初始预算 18 GAS、单笔上限 6 GAS、两个开户名额。前一笔开户后剩余 12 GAS 和一个名额。小林是对第二位申请人的称呼。来源只有 1 GAS，申请转 2 GAS 被拒。改为 1 GAS 后需重新授权。成功后费用为 5 GAS 系统费和 1 GAS 网络费。这些费用只描述各自的演练。
- 第 7 至 9 页供排查、失钥分流与上线核验。先区分未入块、已入块和应用执行结果，再决定是否重新授权。中文首次介绍入块时说明交易已记录在区块中，客服用“交易编号（哈希）”帮助用户定位。只收集必要公开信息。没有可用权限也没有预设恢复路径时，不承诺重置。末页链接四份提案，编号均指 GitHub 评审记录。

## 生成与检查

从仓库根目录使用 Python 3.11 或更新版本，生成环境使用 ReportLab 4.4.9 和 Windows 字体目录中的微软雅黑、Segoe UI 及 Consolas。可用 `--font-dir` 指定相同字体。每次仅生成指定语言，`--check` 在内存重新构建并逐字节比对，不写文件。输出路径为 `docs/Neo-SmartAccount-PQ-Operations-zh-CN.pdf` 和 `docs/Neo-SmartAccount-PQ-Operations-en-US.pdf`。发布前用 PyMuPDF 2.1 检查 PDF，使用 Poppler 将全部页面导出到临时目录逐页复核。

```text
python -B scripts/publications/joint_operations.py --language zh-CN
python -B scripts/publications/joint_operations.py --language en-US
python -B -m unittest scripts.publications.test_joint_operations
pdftoppm -png -r 100 docs/Neo-SmartAccount-PQ-Operations-zh-CN.pdf preview-zh
pdftoppm -png -r 100 docs/Neo-SmartAccount-PQ-Operations-en-US.pdf preview-en
```

生成只读取本地规范样本和回执，按回执数量线性核对，无网络、密钥、部署和协议变更。回执金额、名额、成败顺序、四节点观测或账户样本有变化时，先复核来源后再更新文案。数据不符、缺字、排版溢出或指定文件与重建结果不一致时命令失败。通过检查仅说明本批材料和本地演练相符，公开网络的启用情况需另行核实。
