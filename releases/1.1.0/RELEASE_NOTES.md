# AutoCommit v1.1.0

## Visual Studio

- 「提交说明」主页可展开本次变更清单。「完整变更」为文件清单、差异和规范提供独立只读窗口，差异窗口支持按文件查看。主页支持 Alt+G 生成或重新生成、Alt+R 刷新。
- 自动识别 TFVC 范围时，如果包含项分布在多个目录，可向上查找共同的已映射目录。手工选择时沿用指定目录。签入前可滚动核对完整清单和说明，默认焦点在「取消」。
- 切换范围时保护未保存的配置和规范。识别失败时保留草稿，重新读取后才能提交。成功提交或签入后清空草稿及撤销记录。

## VS Code

- 多仓库工作区可为不同仓库同时生成说明，同一仓库一次只运行一个生成任务。进度通知显示仓库名，从首次读取暂存内容起即可取消。
- 模型名称缺失时可从通知直接打开生效的配置。等待替换确认期间若暂存内容或原稿发生变化，会保留当前草稿。点击「重新生成」会重新读取原仓库。

## 安装与验证

在发布页按编辑器选择 VS 2019、VS 2022 17.14 或 VS Code 桌面版的 VSIX。Windows 用户可运行 `Get-FileHash -Algorithm SHA256 <安装包路径>` 并核对 [SHA256SUMS.txt](https://github.com/Haiezan/AutoCommit/releases/download/v1.1.0/SHA256SUMS.txt)。

本版 Visual Studio Release 重建为 0 警告、0 错误。49 项 .NET 测试、27 项 Node 测试及 Windows DPAPI 凭据检查通过。三个 VSIX 的内部版本均为 1.1.0。VS Code 打包成功，打包工具提示缺少 LICENSE 文件。

开发期间已在 VS 2019 实验实例中用临时 Git 仓库和模拟模型抽验读取、生成、审核窗口及取消，详见[实机抽验报告](https://github.com/Haiezan/AutoCommit/blob/v1.1.0/docs/UI_UX_OPTIMIZATION_REPORT.md)。本次发布未重跑编辑器 GUI 验收，也未连接真实模型或 TFVC 服务器。
