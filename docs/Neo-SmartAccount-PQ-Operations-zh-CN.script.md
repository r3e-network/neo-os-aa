# Neo N3 的后量子时代账户系统

运营指南逐页讲稿

小林是示例用户。应用代付与开户迁入分别来自两组本地四节点测试。金额仅供演示。

## 1  Neo N3 的后量子时代账户系统

小林来问，参加社区活动能不能用原账户？如果赞助计划允许这个地址和这项操作，她可以直接参加，不必开户或预存 GAS。

小林还想把最后 1 GAS 转到新账户。我们用两组本地四节点记录，练习怎样解释付款人、剩余次数和到账结果。

**核对依据**

- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md
- 依据　封面插图 scripts/templates/account-lattice.png

## 2  小林要换收款地址吗？

先问小林，是参加应用活动，还是把 1 GAS 从传统账户转到新的智能账户？参加活动可使用原地址。迁入要用新地址，日后在智能账户中换钥仍沿用这个地址。

签名让网络核实一笔交易是否得到授权。后量子签名旨在让未来的量子计算机也难以伪造这种授权。使用前要确认钱包和网络都支持。

**核对依据**

- 依据　protocol/NEO_SmartAccount_Protocol.md §§1.1, 2, 4.1
- 依据　protocol/neps/nep-smartaccount-client-interop.md §3
- 依据　docs/engineering/PAYMASTER-SCOPES.md § What the sponsor authorizes

## 3  开户和转入资产分别需要谁同意？

请小林在自己的钱包中核对每笔授权的用途。新账户签署开户，旧账户签署转出，赞助方只负责符合条件的费用。

如果钱包显示的付款人或到账金额与预期不符，请小林暂停签名。只开户时，无须旧账户批准转出。

**核对依据**

- 依据　protocol/neps/nep-smartaccount-paymaster.md § Transaction and witness
- 依据　protocol/NEO_SmartAccount_Protocol.md §§4.2, 4.6

## 4  谁付手续费，操作失败还收费吗？

普通交易入块后执行失败，付款账户仍要付费。仅凭钱包报错不能判断是否扣费，须核对最终交易结果。

Paymaster 可以资助指定应用的操作，也可以单独资助开户和迁入。每份计划只需赞助方批准一次，用户逐笔确认。失败不扣费，也不消耗计划次数。

**核对依据**

- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 开户与迁入对照
- 依据　protocol/neps/nep-smartaccount-paymaster.md § Admission and settlement
- 依据　docs/engineering/NEO-EXPRESS-SPONSORSHIP.json observations[2]

## 5  已有账户可以直接参加代付活动吗？

请活动负责人先确定谁能参加。可以公开，也可以列出一到六十四个地址。老用户能用原来的单签、多签或智能账户主授权，不必换地址或改签名方式。

请核实指定应用的版本、领取操作和活动编号。若应用升级，请先停用旧报价，重新确认计划。另一项节点测试表明，转调其他合约或临时加载脚本都不能获得代付。

这次名单计划给 A 和 B 共三个名额，每个地址最多两次。拿到报价不会预留名额，预算也不会冻结赞助人的资金。

**核对依据**

- 依据　docs/engineering/PAYMASTER-SCOPES.md §§ What the sponsor authorizes, Execution boundary
- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 应用代付与定向迁入
- 依据　protocol/neps/nep-smartaccount-paymaster.md §§ Application action, Address list and usage

## 6  小林改签 1 GAS，转账成功后赞助方才付费

现在换一份独立的开户计划。它也有 18 GAS，只有两个开户名额。每个新账户只能用一次。前一笔开户用去 6 GAS 和一个名额。小林的新账户可以从零 GAS 开始。

小林的旧地址只有 1 GAS。申请转出 2 GAS 被拒后，没有开户，前两行的余额、预算和名额都相同。她重新确认并签署 1 GAS 后，全额到账。赞助方付了 5 GAS 系统费和 1 GAS 网络费。

如果计划允许仅开户，小林可选择不迁入。若指定必须迁入，就要核实转出地址、代币、金额及新收款地址。改金额要请她重新签名。

**核对依据**

- 依据　docs/engineering/NEO-EXPRESS-PAYMASTER.json observations[0..2]
- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 初版开户与迁入的四节点存档
- 依据　tests/localchain/neo-express-paymaster.active.cjs · terms
- 依据　docs/engineering/PAYMASTER-SCOPES.md § What the sponsor authorizes

## 7  用户说“没到账”，先查交易结果

可以这样答复小林。“请先别重复转账。告诉我所用网络和交易编号，我来核对这笔交易有没有完成。”

如果查不到结果，请记录提交时间和钱包显示的状态，转交技术团队。只有确认原交易已失效或明确遭拒后，才讨论重新提交。若回执显示成功但余额不符，也要升级处理。

**核对依据**

- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 开户与迁入对照
- 依据　protocol/neps/nep-smartaccount-paymaster.md § Admission and settlement
- 依据　docs/engineering/NEO-EXPRESS-SPONSORSHIP.json observations

## 8  A 的第三次申请被拒，B 还能用吗？

回到第 5 页的应用计划。先核对名单与活动编号。地址 C 没有入选，A 填错活动编号时也被拒绝，两笔都没花钱。表中从 A 填对活动编号后的第一次申请算起。

A 成功一次后，系统会显示“用过”。这只能说明有过成功记录，不能说明个人次数已用尽。第二次成功后，A 才达到上限。

可以这样回复。“您的地址已成功使用两次，第三次没有扣费。您看到的剩余名额仍可供其他符合条件的地址使用。”后来 B 成功用掉最后一次。改成自付前，请用户看清费用并重新确认。

**核对依据**

- 依据　docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json observations[1..6]
- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 应用代付与定向迁入
- 依据　docs/engineering/PAYMASTER-SCOPES.md § Encoding and integration

## 9  换了密钥，还需要通知付款人吗？

先区分换钥和首次迁入。四节点的另一项测试中，账户先付出 1 GAS，更换同一种算法下的密钥，再付出 1 GAS。两笔款项都从同一地址转出。

如果多人共同管理，个人可能不能单独批准交易。换钥后请查看仍有效的权限，按需重新授权日常服务。地址相同无法证明旧设备仍可使用。

**核对依据**

- 依据　docs/engineering/NEO-EXPRESS-PQ-ROTATION.json results[0..2]
- 依据　protocol/NEO_SmartAccount_Protocol.md §5.1
- 依据　protocol/neps/nep-smartaccount-client-interop.md §3

## 10  手机丢了，客服能帮小林做什么？

只问小林是否有备份，切勿要求她把备份发来。请她在可信钱包中自行恢复，核对账户记录与现有签名权限。旧备份可能只对应已经失效的密钥。

如果她提前设置了守护人，达到规定人数后可以申请恢复。要等到允许执行的时间，再完成最后一次确认。没有现有授权或恢复方案时，客服可以记录问题，但不能承诺找回。

**核对依据**

- 依据　protocol/NEO_SmartAccount_Protocol.md §§4.5, 5.1
- 依据　protocol/neps/nep-smartaccount-client-interop.md §3
- 依据　protocol/neps/nep-pq-wallet.md

## 11  上线前，哪些结果必须核实？

让技术、财务和客服分别确认网络、余额和处理流程。客服要能解释两种情况。一种是个人次数用尽但计划还有名额，另一种是用户签名后迁入没有成功。

如果应用升级或计划撤销，先停用旧报价。重新核对付款人和金额。若网络没有启用自动代付，请先暂停发布相关承诺。

**核对依据**

- 依据　protocol/neps/nep-smartaccount-paymaster.md §§ Activation, Admission and settlement
- 依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 执行边界
- 依据　docs/engineering/PAYMASTER-SCOPES.md § Verification
- 依据　docs/engineering/PAYMASTER-NODE.md
