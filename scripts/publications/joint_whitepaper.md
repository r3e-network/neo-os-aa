# 联合技术白皮书的构建与验收

本书面向钱包团队、节点实现者与账户持有人。用同一个收款地址串联密码算法的选择与链上授权。前四笔交易取自公开的互操作样本，门限、会话与恢复为独立推演。正文应明确标出两者的边界，保留独立白皮书及其生成流程。

## 来源与边界

- 规范以 `protocol/NEO_SmartAccount_Protocol.md` 及 `protocol/neps/` 为准。配置、ABI 和向量从 `protocol` 的 JSON 文件读取。
- 从 `tests/fixtures/sa-registered-key.json` 验算初始与轮换后公钥的承诺、四份真实序列化样本的签名者字段、固定的 60 字节脚本、收款地址与长度。绝不使用私钥、在线 RPC 或外部服务。样本不代表主网激活或已广播。
- 产物为 19 页 A4 中文 PDF，使用可选择的文字、内嵌字体和矢量图。提供目录、章节书签、精确脚本字节图、验证流程以及 8 个规范草案链接。第 13 页区分原生逐笔代付与未定义的条件自动扣费。仅替换 `docs/Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf`。不改变协议、客户端或部署配置。

## 本地生成与复核

在仓库根目录使用 Python 3.11 及以上版本。生成使用 ReportLab 4.4.9，产物回归沿用仓库的 PyMuPDF 1.25.5 接口。字体目录需包含微软雅黑、Consolas 和 Segoe UI 字体文件 `msyh.ttc`、`msyhbd.ttc`、`consola.ttf`、`segoeuib.ttf`，默认取 Windows Fonts。可用 `--font-dir` 指定包含相同字体的目录。字体仅随 PDF 子集嵌入，不在仓库另行分发。

```text
python -B scripts/publications/joint_whitepaper.py
python -B scripts/publications/test_joint_whitepaper.py
pdftoppm -r 100 -png docs/Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf preview
```

使用临时目录作为预览输出前缀的父目录。逐页检查脚本图、表头、数字与图例的对齐和换行。测试核对页数、内嵌字形、导航、关键数字、链接和可读区域。数据不一致、缺少字体、文字超宽或越界均应中止生成，保留原 PDF。生成器在内存中组装单个文档，不渲染位图或执行链上操作。该项目是设计说明，技术验收不替代共识测试、形式化实现证明或密码算法审查。
