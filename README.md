# 种田小村 · 村民怎么知道你送过谁一束花？

**有独立记忆的游戏 NPC**　·　Unity 6　·　C#　·　Ollama　·　Qwen3.5-4B

玩家和小梅聊起院子，她说花快开了。过几天再去问，她会把花送给你。没在场的村民对这件事一无所知，直到有人把消息传给他们。

我用五名村民做了一个能玩的实验，探索角色如何记住亲历的事、转述别人的见闻，并让这些信息影响好感、对话和后续任务。尤其想验证一件事——**同一个事件，不同角色应该拥有不同的记忆。**

[49 项自动检查记录](docs/smoke-report.txt) · [完整玩法与构建说明](GUIDE.md) · [记忆系统](Assets/Scripts/Memory.cs) · [线索与奖励](Assets/Scripts/Hooks.cs)

![种田小村运行画面，左侧是村庄，右侧是实时性能面板](docs/screenshots/01-开局.png)

## 一条线索的生命周期

| 第一次聊天 | 到期后再次追问 |
| --- | --- |
| ![小梅提到院子里的花](docs/screenshots/02-线索-聊到话题.png) | ![小梅兑现承诺，玩家拿到鲜花](docs/screenshots/15-线索-兑现.png) |
| 说到“院子”才透露线索，背包里还没有花。 | 到期后匹配到之前的话题，结算鲜花和好感，线索变为已兑现。 |

1. 走到小梅旁边，按空格，问“你家院子里种了些什么呀？”。
2. 记下她提到的花。提前追问一次，观察背包没有增加鲜花。
3. 回家休息，等她提到的日期到了再问“上次你说的花开了吗？”。
4. 按 **F2** 看[记忆面板](docs/screenshots/14-记忆面板.png)。按 **F3** 存档，再读回较早的存档，检查当时的线索阶段和物品数量。

## 我怎样处理记忆与状态

| 问题 | 实现 | 建议阅读 |
| --- | --- | --- |
| 同一件事要保存几份？ | 事件正文只存一次。每个角色持有独立引用，记住自己是参与者、目击者还是听别人转述 | [Memory.cs](Assets/Scripts/Memory.cs) |
| 听说别人吃亏，也会同样生气吗？ | 按情感、重要度和来源计算好感。测试中同一件负面事件，亲历者扣 25 点，听到转述者扣 2.5 点 | [RecomputeAttitude 与 Gossip](Assets/Scripts/Memory.cs) |
| 对话该带上哪几件事？ | 只检索该村民知道的事件，按重要度、新近度、字面重合和来源排序，最多取 4 条进入提示词 | [Memory.cs](Assets/Scripts/Memory.cs) · [Hud.cs](Assets/Scripts/Hud.cs) |
| 模型说送花，背包就该加一吗？ | 模型可以提议线索，代码校验话题、物品和到期时间。只有满足条件才能领取，重复追问不会重复发奖 | [Hooks.cs](Assets/Scripts/Hooks.cs) · [Dialogue.cs](Assets/Scripts/Dialogue.cs) |
| 等模型回复时读档怎么办？ | 玩家对话优先于夜间整理。读档和新游戏都会更新版本号，返回时若版本已变就丢弃旧结果 | [Llm.cs](Assets/Scripts/Llm.cs) · [Game.cs](Assets/Scripts/Game.cs) |

角色平时用效用评分安排日常活动，寻路采用共享 BFS 距离场。模型负责自由对话和夜间整理。这一分工来自我在 [NPC Lab](https://github.com/SmokieFish/npc-lab) 中对七种策略的比较。

## 运行原型

用 Unity Hub 打开仓库根目录，建议使用构建时的 **6000.0.85f2**。打开 [Main.unity](Assets/Scenes/Main.unity) 后点击 Play。场景由代码生成。

- **无需模型即可开始。** 未连接 Ollama 时使用固定回复。要观察生成对话和夜间整理，先启动本机 Ollama 并执行 `ollama pull qwen3.5:4b`。地址和模型可通过 `OLLAMA_URL`、`NPC_MODEL` 配置。
- **操作。** WASD 移动，空格交谈，E 互动，数字 1–6 切换工具。F1 看队列和推理延迟，F2 看记忆，F3 管理存档。
- **Windows 构建。** 在 Unity 菜单选择 **Tools → 生成 Windows 可执行文件**。仓库提供工程源码，构建后在项目根目录运行以下命令。

~~~powershell
.\Build\FarmNpc.exe -smoketest -smokeout .\SmokeOutput
~~~

[自动化脚本](Assets/Scripts/SmokeTest.cs) 会走完预设流程、记录检查结果和截图，使用带 `smoke-` 前缀的独立存档。完整的生成式对话检查需要连接本地模型。

## 怎么验证

历史 Windows 构建连续运行三轮，每轮 **49 项检查全部通过**。仓库保留[其中一轮的报告](docs/smoke-report.txt)及[过程截图](docs/screenshots)。该轮记录了 14 次模型调用，其中 11 次对话、3 次后台任务，失败 0 次。对话平均等待 2.06 秒，P95 为 3.26 秒。样本量较小，仅用于说明这轮测试。

同一轮中，14 件事件对应 20 条角色引用，共享正文有 278 个字符。如果每个角色都复制正文，则需要 389 个字符。这个比较只统计文字长度，未测量对象和索引的实际内存开销。

**目前的限制**　线索匹配依赖字面重合，换一种说法可能漏掉，模型台词也可能提前作出承诺。固定流程能检查状态和奖励逻辑，真实玩家是否能自然地发现线索还需要试玩验证。

[完整操作、配方与素材署名](GUIDE.md) · [跨会话检索实验](https://github.com/SmokieFish/companion-lab) · [跨角色委托原型](https://github.com/SmokieFish/brinebell)
