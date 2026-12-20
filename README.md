<p align="center">
<img src="https://i.loli.net/2020/08/30/sn8ov9cYDCGeWPk.png" alt="哔哩应用图标"/>
</p>

<div align="center">

# 哔哩 · BiliBili UWP

[![GitHub release](https://img.shields.io/github/v/release/MsintX/BiliBili-UWP)](https://github.com/MsintX/BiliBili-UWP/releases)
[![GitHub downloads](https://img.shields.io/github/downloads/MsintX/BiliBili-UWP/total)](https://github.com/MsintX/BiliBili-UWP/releases)
[![GitHub stars](https://img.shields.io/github/stars/MsintX/BiliBili-UWP)](https://github.com/MsintX/BiliBili-UWP/stargazers)
[![GitHub forks](https://img.shields.io/github/forks/MsintX/BiliBili-UWP)](https://github.com/MsintX/BiliBili-UWP/network/members)

一款基于 UWP 的第三方哔哩哔哩客户端。

**本仓库是从 [Richasy/BiliBili-UWP](https://github.com/Richasy/BiliBili-UWP) fork 的维护分支。**

</div>

## 项目状态

上游项目曾停止维护。本仓库在原有代码基础上继续进行兼容性维护和问题修复，重点处理哔哩哔哩接口变化导致的异常，并修复应用自身的问题。

这是一个非官方第三方客户端，与哔哩哔哩及其运营方没有官方关联。项目依赖哔哩哔哩提供的网络接口；接口、登录策略或风控规则发生变化时，部分功能可能无法正常工作。修复工作不代表能够保证所有功能始终可用。

本项目主要用于学习、研究和个人使用，不提供直播观看及视频下载功能。应用中可选的清晰度受账号权限和视频源限制，并不意味着所有用户都能获得对应清晰度的片源。

## 功能与界面

应用提供桌面模式和平板模式两种界面布局。

**桌面模式**

![桌面模式]([https://i.loli.net/2020/08/30/Y4vV6LjIxwidhBk.png](https://raw.githubusercontent.com/MsintX/BiliBili-UWP/refs/heads/master/BiliBili-UWP/Assets/ReadMe/desktop.png))

**平板模式**

![平板模式]([https://i.loli.net/2020/08/30/ywEBWn3Vr94k16x.png](https://raw.githubusercontent.com/MsintX/BiliBili-UWP/refs/heads/master/BiliBili-UWP/Assets/ReadMe/mobile.png))

桌面模式采用较高的信息密度，适合键鼠操作和较大的显示器；平板模式更偏向触摸操作，并采用横向滚动的内容布局。

## 开发环境

项目使用 C#、XAML 和 Universal Windows Platform (UWP) 开发。

| 项目 | 配置 |
| --- | --- |
| 项目类型 | UWP 应用 |
| 目标 SDK | Windows 10 SDK 10.0.18362.0 |
| 最低系统版本 | Windows 10 版本 1809（Build 17763） |
| 推荐 IDE | Visual Studio 2022 或 Visual Studio 2026 |
| 必需组件 | 通用 Windows 平台开发工作负载（若无此工作负载，请在 WinUI应用程序开发 工作负载中勾选 通用Windows平台工具 |

请使用支持该项目格式的 Visual Studio，并安装对应的 Windows 10 SDK。仓库中的项目配置可能需要根据本机 SDK 和证书环境调整。

## 构建与运行

1. 克隆本仓库：
   `git clone https://github.com/MsintX/BiliBili-UWP.git`
2. 使用 Visual Studio 打开解决方案文件。
3. 还原 NuGet 依赖。
4. 根据本机环境选择目标架构和构建配置。
5. 如需部署安装包，在应用程序包清单中配置并生成自己的测试签名证书。
6. 生成并部署应用。

由于应用使用测试证书签名，安装从源码构建的程序包时，可能需要先将对应证书导入本机的受信任证书存储区。请只安装自己构建或明确可信来源提供的程序包。

## 下载安装

如果有可用的预编译版本，可在 [GitHub Releases](https://github.com/MsintX/BiliBili-UWP/releases) 页面查看。请确认安装包来源可信，并根据压缩包内的说明进行安装。

## 项目结构

| 项目 | 说明 |
| --- | --- |
| `BiliBili-Controls` | 公共及自定义控件 |
| `BiliBili-Lib` | 数据模型、枚举、公共工具及哔哩哔哩接口服务 |
| `BiliBili-Notification` | 后台任务及动态通知相关功能 |
| `BiliBili-UWP` | UWP 主程序，包含页面、布局、控件、主题和应用逻辑 |

应用主要通过 `AppViewModel` 管理运行时状态，并由 `BiliViewModel` 连接界面与哔哩哔哩服务。播放器相关实现位于主项目的 `Components/Controls` 中。

## API 定义

接口定义及相关模型可参考 [Api.cs](https://github.com/MsintX/BiliBili-UWP/blob/master/BiliBili-Lib/Models/Others/Api.cs)。

## 常见问题

原上游项目的文档可供参考：[常见问题](https://www.richasy.cn/document/bilibili/qa.html)。由于上游文档可能已经过时，其中的说明不一定适用于当前维护版本。

## 许可证

本项目采用 **GNU General Public License v3.0（GPL-3.0）**。完整许可条款见仓库根目录的 [LICENSE](LICENSE) 文件。

本仓库基于上游项目修改。原作者及其他贡献者的版权和署名仍归其各自所有；本仓库的修改部分遵循本项目许可证及适用的上游授权条款。

## 鸣谢

排名不分先后：

- [云之幻](https://github.com/Richasy) — 原项目作者
- [蓝火火](https://github.com/cnbluefire)
- [Dino Chen](https://github.com/DinoChan)
- [逍遥橙子](https://github.com/xiaoyaocz)
- [NSDanmaku](https://github.com/xiaoyaocz/NSDanmaku)
- [SYEngine](https://github.com/xqq/SYEngine)
- [JustinXinLiu/Continuity](https://github.com/JustinXinLiu/Continuity)
