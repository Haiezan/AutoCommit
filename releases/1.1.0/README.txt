AutoCommit 1.1.0
开发者：Jason Jia

安装包：
- AutoCommit-VS2019-1.1.0.vsix：Visual Studio 2019
- AutoCommit-VS2022-1.1.0.vsix：Visual Studio 2022 17.14
- AutoCommit-VSCode-1.1.0.vsix：VS Code 桌面版

Visual Studio 请运行对应版本的 VSIX 安装程序，安装后重启编辑器。
VS Code 请在命令面板运行「扩展: 从 VSIX 安装」，选择 VSCode 安装包。
在 PowerShell 运行 Get-FileHash -Algorithm SHA256 <安装包路径>，与 SHA256SUMS.txt 中对应文件的校验值比对。

本版变化与验证详情见 RELEASE_NOTES.md。
GitHub Release：https://github.com/Haiezan/AutoCommit/releases/tag/v1.1.0
