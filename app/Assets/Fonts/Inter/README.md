# Inter 界面字体

- 版本：Inter 4.1。
- 官方发布页：https://github.com/rsms/inter/releases/tag/v4.1
- 来源压缩包：https://github.com/rsms/inter/releases/download/v4.1/Inter-4.1.zip
- 文件从官方压缩包的 extras/ttf 目录原样提取，未修改；包含普通 Inter 字族的 9 种字重及对应斜体，共 18 个静态 TTF 文件。
- 主程序集嵌入策略：`app/Parergon.App.csproj` 按 UI 实际使用字重精准嵌入 4 个直立静态 TTF（`Inter-Regular.ttf`、`Inter-Medium.ttf`、`Inter-SemiBold.ttf`、`Inter-Bold.ttf`，共约 1.67 MB），未嵌入其余 14 个零使用文件以控制安装包体积。
- 仅用于 Parergon 软件界面；水印字体配置独立维护。
- 许可证：SIL Open Font License 1.1，完整原文见 LICENSE.txt（同一官方压缩包）。

## SHA-256

来源压缩包 Inter-4.1.zip：9883fdd4a49d4fb66bd8177ba6625ef9a64aa45899767dde3d36aa425756b11e

| 文件 | SHA-256 |
| --- | --- |
| Inter-Black.ttf | 6342d3ea6dc088b43867f615e807d898adf100c93edb978b8e52c5eb71a264da |
| Inter-BlackItalic.ttf | 1737f7d5b391520e9adcc3ea8c730a0854fe6fdd9b9c93c4100c89beb215a931 |
| Inter-Bold.ttf | 288316099b1e0a47a4716d159098005eef7c0066921f34e3200393dbdb01947f |
| Inter-BoldItalic.ttf | 948405a16cdc62701da5f4005ed068ca5f4d27061d98f7974ccfc37831d9581d |
| Inter-ExtraBold.ttf | e6756ad5690b77606aa62249a7b420d9902d45cae4b0048a24911fd4324b0a22 |
| Inter-ExtraBoldItalic.ttf | 31b58a00cb9e8d00cb936057285282310e81d2f834461264c543c96983af64a6 |
| Inter-ExtraLight.ttf | f3c7079d9eb4a799251a844acea9eb55f99094479306e2ac1bee875dd9f7ae80 |
| Inter-ExtraLightItalic.ttf | 22fca887d9a9336e8a29601b19683947a57b53911c74e251c3657ee798635275 |
| Inter-Italic.ttf | bbc051dd204b5019a1aa0bc0ae2aa8a05ab13e7a3f979fa357631dc7feb6833a |
| Inter-Light.ttf | 164414f0aacbe98a7e64addc43f7b3bfd2e32f7b90e101feeab227f14c371bda |
| Inter-LightItalic.ttf | c3f9efa776957eefaeac8a2991a990fd1bba6cb928dbaeab7abd0655f3a7693c |
| Inter-Medium.ttf | 97ad806f526e41546d46365bb3a393145f75b7b1568913db74549ad8b8dba872 |
| Inter-MediumItalic.ttf | 51c2c8d7c36f7c26e6e2678b5c3069b329bde9a081154553b0f5bc2d4fc14075 |
| Inter-Regular.ttf | 40d692fce188e4471e2b3cba937be967878f631ad3ebbbdcd587687c7ebe0c82 |
| Inter-SemiBold.ttf | 78a843fade9d4612a5567302fb595b56976eb5fcebf4fea5a5912d638bafcde3 |
| Inter-SemiBoldItalic.ttf | eff2930c3d3b35d3fcf5f76252b6baef4c3e907d9d2fde1d16cf5d417f8deef4 |
| Inter-Thin.ttf | 22453f995345e5618d539315a8501f4c74ca41d1898ce44e7d1b8206f0d097d4 |
| Inter-ThinItalic.ttf | d89ffb2849ef91246283de40a929f671b6e0c8ad1c235701f9362fb0406b4cce |
| LICENSE.txt | 262481e844521b326f5ecd053e59b98c8b2da78c8ee1bdbb6e8174305e54935a |
