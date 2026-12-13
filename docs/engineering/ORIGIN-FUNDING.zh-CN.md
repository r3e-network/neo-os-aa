# 首次开户由谁支付 GAS

普通单钥开户与可选 `neo-sa-origin/v1` 都必须先确定有足够 GAS 的付款人。使用同一组公开测试向量，在独立快照中比较未开户代理自付与已开户代理代付。自付时新代理位于 `Signers[0]`。代付时已开户账户居首且作用域为 `None`，新代理位于 `Signers[1]`，作用域为 `CalledByEntry`。开户授权仍由新代理给出。

先试算执行费并按完整见证计价，再按最终费用重新签名。检查零余额和费用不足时的原生交易准入结果、余额恰足时的准入和执行结果，读回地址、模式、当前密钥和权限纪元。普通单钥开户预期为纪元 1。可选方案同笔切换到日常密钥，预期为纪元 2。若用户未准备付款人，不能把能离线计算地址当作已经开户。

本实验仅使用测试快照。没有广播交易、修改共识或结算区块费用，金额以 datoshi 计。

## 实测结果

原生交易准入检查首位签名人的余额。四组交易的见证均可验证，付款人余额为零或比总费用少 1 时，准入都返回 `InsufficientFunds`。余额恰好足额时，准入返回 `Succeed`，应用执行均为 `HALT`。两组代付交易中的新代理在准入时余额均为零。

| 开户路径 | 付款人 | 交易字节 | 网络费 | 系统费 | 合计 | 当前算法 | epoch |
| --- | --- | ---: | ---: | ---: | ---: | --- | ---: |
| 普通单钥 | 新代理 | 5,450 | 15,280,922 | 222,530,866 | 237,811,788 | ML-DSA-65 | 1 |
| 普通单钥 | 已开户代理 | 5,600 | 18,380,564 | 222,530,866 | 240,911,430 | ML-DSA-65 | 1 |
| origin 同笔换钥 | 新代理 | 5,703 | 15,533,922 | 236,247,425 | 251,781,347 | P-256 | 2 |
| origin 同笔换钥 | 已开户代理 | 5,853 | 18,633,564 | 236,247,425 | 254,880,989 | P-256 | 2 |

四组都复用 `sa-origin-v1.json` 的 ML-DSA-65 开户公钥，读回的代理地址字节均为 `76796aae2fa2987775ba13dec45c6bea838f605a`。该向量的日常密钥为 P-256，代付代理也使用 P-256。在这一配置下，代付多出 150 字节和 3,099,642 datoshi 网络费，系统费相同。其他签名方案或链上费率需要重新试算。[原始数据](ORIGIN-FUNDING.json)记录了每组准入结果。

## 复现

在仓库根目录使用 PowerShell，预先将 `NEOOS_NATIVE_CORE_SOURCE` 指向已准备的独立内核工作区。输出写入临时目录。

```powershell
$art = Join-Path $env:TEMP ('sa-origin-' + [guid]::NewGuid())
$env:SA_ORIGIN_FUNDING = Join-Path $art 'origin.json'
$addon = (Resolve-Path 'formal/research/OriginFunding.targets').Path
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --artifacts-path $art -p:UovIsPkcAutoBuild=false -p:UovIsPkcFetch=false "-p:CustomAfterMicrosoftCommonTargets=$addon" --filter FullyQualifiedName~OriginFunding
Get-Content -LiteralPath $env:SA_ORIGIN_FUNDING
```
