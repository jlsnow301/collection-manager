# rimworld-modding

[English](README.md) | [简体中文](README.zh-CN.md)

给 AI 用的 RimWorld 模组开发知识库 + 工具链。**不让模型凭内部记忆编API。**

RimWorld 模组开发有个特殊问题：游戏 API 没有官方文档，模型只能靠训练数据里的记忆猜——于是会写出看起来合理但根本不存在的 `Map.Tile.biome`，`GrowthSeasonNow`的参数顺序也猜错。本项目把**实际安装的游戏程序集**变成可精确grep 的 API 真相源，让"查签名"变成一条命令。

[![skills.sh](https://skills.sh/b/zyphraxns/rimworld-modding)](https://skills.sh/zyphraxns/rimworld-modding)

## 安装

```bash
npx skills add zyphraxns/rimworld-modding
```

## 为什么不是纯文档

文档不会被自动加载，AI 不主动读就等于不存在。所以分三层：

| 层 | 作用 |
|---|---|
| `SKILL.md` | 入口。Skill 机制保证任务匹配时自动加载，这是唯一能对 AI 强制约束的地方 |
| `guides/` + `reference/` | 知识正文。承载脚本查不到的经验：版本陷阱、构建坑、性能约束 |
| `tools/` + `api/` | 机械保证。签名从程序集提取，编译由脚本强制 |

## 快速上手

```bash
# 0. 检查前置条件（一趟跑完，列出所有缺失项）
./tools/rwapi.sh doctor

# 1. 生成 API 语料（首次必做，约 30 秒）
./tools/rwapi.sh rebuild

# 2. 查 API 签名
./tools/rwapi.sh find GrowthSeason        # 模糊搜索
./tools/rwapi.sh type Verse.Pawn             # 完整签名，含参数名
./tools/rwapi.sh game-only find Mutant       # 用游戏本体复核（ref 有已知缺陷）

# 3. 验证编译
./tools/verify-csharp.sh --list                    # 列出本机可编的 csproj
./tools/verify-csharp.sh --project <path.csproj>   # 验证
```

## 配置

这里没有任何写死到某台机器上的东西。用环境变量把工具指向你自己的安装：

| 变量 | 含义 | 未设置时的默认行为 |
|---|---|---|
| `RW_GAME_DLL` | 游戏本体的 `Assembly-CSharp.dll` 路径 | 先从 `RW_RIMWORLD` 推导，再按当前平台尝试 Steam/GOG 默认路径 |
| `RW_REF_DLL` | `Krafs.Rimworld.Ref` 包里的 `Assembly-CSharp.dll` 路径 | 从你的 NuGet 包缓存自动探测 |
| `RW_MODS_DIR` | 你的 `Mods/` 目录 | 由 `RW_GAME_DLL` 推导 |
| `RW_DOTNET` | `dotnet` 可执行文件 | 走 `PATH` 里的 `dotnet` |

找游戏程序集时注意，托管目录是平台相关的：

| 平台 | Managed 目录 |
|---|---|
| Windows | `<RimWorldInstall>/RimWorldWin64_Data/Managed/` |
| macOS | `<RimWorldInstall>/RimWorld.app/Contents/Resources/Data/Managed/` |
| Linux | `<RimWorldInstall>/RimWorldLinux_Data/Managed/` |

**macOS 版游戏在一个 `.app` 包里。** 一个常见坑：程序集**不在**可执行文件旁边，而是埋在 `Contents/Resources/Data/Managed/`；而 `Mods/` 在这个包的顶层。所以你要的两个路径长这样：

```bash
export RW_RIMWORLD="<你的RimWorld 安装路径>"
# macOS:   $RW_RIMWORLD            = /Applications/RimWorld.app
# Windows: $RW_RIMWORLD            = C:\Program Files\RimWorld
# Linux:   $RW_RIMWORLD            = ~/.local/share/RimWorld
export RW_GAME_DLL="$RW_RIMWORLD/Contents/Resources/Data/Managed/Assembly-CSharp.dll"   # macOS
./tools/rwapi.sh rebuild
```

如果 `dotnet` 不在 `PATH` 里，用 `RW_DOTNET` 传完整路径。常见安装位置：

| 平台 | `dotnet` 典型路径 | 通常来自 |
|---|---|---|
| macOS | `/usr/local/share/dotnet/dotnet` | 官方安装器 / Homebrew |
| Windows | `C:\Program Files\dotnet\dotnet.exe` | 官方安装器 |
| Linux | `/usr/share/dotnet/dotnet` 或 `~/.dotnet/dotnet` | 发行版软件包或 `dotnet-install.sh` |

有些安装会把 `dotnet` 写进**系统级**profile 而不是你的 shell profile，于是在交互式终端里可用、在被裁剪过的非交互 shell 里却不可用。如果工具报找不到 `dotnet`，用 `RW_DOTNET` 传完整路径，不要去折腾 shell 配置。

**换版本也能用。**把 `RW_GAME_DLL` / `RW_REF_DLL` 指向你自己的程序集，重新跑 `rebuild`。`guides/version-guards.md` 里的差异表是在 1.5/1.6 上实测的——换版本请自己重跑 `./tools/rwapi.sh diff` 重新生成。

## 本仓库数据是在什么条件下测出来的

本文引用的所有实测数据都来自同一台机器：**RimWorld 1.5.4409 rev1090**（GOG，macOS），配合 **.NET SDK**，目标框架 **`net472`**。

- 把这里的版本号、类型数、差异条数都当作**那一次安装的采样结果**，不是 RimWorld 的固有属性。你机器上的数字会不一样。
- 从数据里得出的**结论**才是可移植的部分。结论通用，具体数字只是举例。
- 版本相关的内容都在行内明确标注了。如果某条结论只对部分 1.5 补丁版本成立，那里会写出来。
- 想要自己机器上的数字，就对自己的安装重跑一遍工具。这正是整套工具链的意义。

## 目录

```
SKILL.md                      入口
README.md                     英文版（GitHub 默认展示）
README.zh-CN.md               本文件
api/                          派生数据 —— 不提交，跑 `rebuild` 生成
  ref/INDEX.md                编译参照的类型索引（grep 定位用）
  ref/types/*.md              每个类型一个文件
  game/                       游戏本体的同一份东西（运行时真相）
guides/
  version-guards.md           1.5/1.6 差异 + 守卫写法模板
  real-mod-usage.md           真实模组 API 用法（路径指引，非代码摘录）
  new-mod-template.md         新建模组工程模板
  forking-mods.md             fork 别人模组会遇到的坑
reference/
  build-and-verify.md         通用构建知识 + 错误归因表
  ref-vs-game-diff.txt        编译参照与游戏本体的差异（本地生成）
tools/
  rwapi.sh                    API 查询器入口
  verify-csharp.sh            编译验证
  rwapi/                      提取器源码（C#，net10.0）
```

## 为什么 `api/` 不提交

它是 `rwapi dump` 从本机 DLL 机械派生的，且每份生成的文件都写死了产出它的绝对路径。提交 72 MB 换不来任何信息增量。

任何人 clone 后跑一次 `./tools/rwapi.sh rebuild` 就生成自己的副本——和 `Cargo.lock` 一个逻辑。

## 两个真相源

| | 编译参照（ref） | 运行时真相（game） |
|---|---|---|
| 是什么 | NuGet `Krafs.Rimworld.Ref 1.5.4104` | 你游戏安装里的真实程序集 |
| 角色 | **编译时能过的签名** | **实际运行时**——装进 `Mods/` 跑的是它 |

两者存在差异。确切条数是一次安装的实测结果——跑 `./tools/rwapi.sh diff` 拿当前清单——但差异的**形态**在 1.5 系列里是稳定的：编译参照落后于游戏本体，所以游戏已经改名或删掉的成员，在参照里依然存在，编译能过，运行时炸。

一个在 1.5.4409 上真实踩过的例子——变异体 API 统一加了 `PlayerControlled` 后缀：

| ref 给的（错） | 游戏真实（对） |
|---|---|
| `MapPawns.ColonyMutants` | `MapPawns.ColonyMutantsPlayerControlled` |
| `MapPawns.SpawnedColonyMutants` | `MapPawns.SpawnedColonyMutantsPlayerControlled` |
| `PawnsFinder.AllMaps_ColonyMutantsSpawned` | `PawnsFinder.AllMaps_ColonyMutantsSpawnedPlayerControlled` |
| `MutantDef.showOnColonistBar` | 游戏已删除 |

> 照 ref 写会**编译失败**。跑 `./tools/rwapi.sh diff` 拿实时清单，不要依赖本文里的数字。

这些具体改名是否存在取决于你的游戏版本——`PlayerControlled` 后缀是 1.5.4409 引入的，更早的 1.5 补丁版可能仍是无后缀的名字。**做法**与版本无关：编译参照和运行时可能不一致，所以任何可疑的签名都用 `./tools/rwapi.sh game-only find <关键字>` 对着游戏程序集复核。

## 前置条件

先跑 `./tools/rwapi.sh doctor`。它一趟检查 .NET SDK、RimWorld 安装、`Krafs.Rimworld.Ref`
包和提取器构建状态，并针对每个缺失项打印该设哪个环境变量。`verify-csharp.sh` 和
`decomp.sh` 出问题时也都指向它。

## 环境要点

- **目标框架是 `net472`**（不是 .NET 8）。构建配置通常叫 **`Release-1.5`**。
- **Harmony：引用 NuGet 包，版本 2.3.3.0** —— `lib.harmony/2.3.3/lib/net472/0Harmony.dll`。配合 `ExcludeAssets="runtime"`，保证永远不把它打进产物。
- **绝对不要从 `Mods/` 拷 `0Harmony.dll`。** 每个已装模组都自带一份，版本会漂移。在上文那次抽样调查的安装里，409 个已装模组含162 份 `0Harmony.dll`——去重后 66 个不同二进制、17 个版本，跨 1.2.0.1 到 2.4.1.0。*你的安装会不一样；但混乱本身才是重点。* 按文件名排序只会给你十七个版本里任意一个。用 NuGet。
- 游戏程序集用 `System.Reflection.Metadata` 读取，这是基础类库自带的东西。不需要反编译器。
- 程序集文件名在 Linux 和 Windows 上**区分大小写**，即使在 macOS 上看起来能用。一个在 Mac 上能解析的 `HintPath`，换到 Linux 立刻失败。

## 许可证

MIT（见 `LICENSE`）。

`guides/real-mod-usage.md` 最初包含 28 段第三方模组源码摘录，其中 `RIMAPI` 和 `RT Solar Flare Shield` 是**GPL-3.0**——保留那些摘录会让本仓库成为 GPL 衍生作品。已全部改写为路径指引。

摘录不可替代的价值只在"这个 API 实际怎么串联使用"，而这个用"去某个文件的某一行读"就能传达。签名本身由 `api/` 机械生成，永远没有从别人代码里抄的必要。

## 写这个工具时踩的坑

都写进了代码注释，这里再列一遍，因为全是工具链层面的问题、还会再咬你一次：

- **用 `System.Reflection.Metadata` 过滤编译器生成物时不能用 `Contains('<')`**——会把泛型签名（`List<Pawn>`）一起误杀。闭包类的特征是 `>d__` / `>b__` / `>c__DisplayClass`，不是任意 `<`。这个 bug 曾让版本差异清单从25 条漏成 12 条。
- **bash 的 `shift` + `"$@"` 会丢失空参数。** 所以 `rwapi.sh` 始终显式传 DLL 路径，不依赖"省略参数让程序自己判断默认"这种技巧。
- `CorHeader` 没有 `AssemblyVersion` 字段，程序集版本要从 `md.GetAssemblyDefinition().Version` 读。
- `MemberDefinitionHandle` 在 `System.Reflection.Metadata` 命名空间，不在 `System.Reflection` 里。
- 用 `find` 扫所有模组目录会超时，要加 `-maxdepth` 并跳过 `obj/` 和 `packages/`。

## 维护

游戏升级后 `api/` 失效。重建：

```bash
./tools/rwapi.sh rebuild      # 重新导出两份 API 语料
./tools/rwapi.sh diff         # 重新生成差异清单
```

版本号变了就更新本文顶部的版本声明和 `guides/version-guards.md` 的差异表。
