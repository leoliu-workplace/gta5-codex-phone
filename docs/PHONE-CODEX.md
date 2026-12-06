# 手机 Codex

Windows 上的 GTA V Legacy 故事模式。游戏手机的联系人使用官方 Codex CLI 实时语音。每次操作确认游戏回执后才报告结果。

## 安装和登录

```powershell
.\bootstrap.ps1 -Mode Doctor
.\bootstrap.ps1 -Mode Install
.\bootstrap.ps1 -Mode Launch
```

找不到游戏时加 `-GameDir`。若未登录，在安装器打印的 Codex 可执行文件上运行 `login`，在浏览器完成 ChatGPT 验证。麦克风权限在 Windows「隐私和安全性 → 麦克风」。输入不对时用 `.\.venv\Scripts\python.exe -m sounddevice` 列出设备，按名称修改 `voice-settings.json` 中的 `input_device`，下次拨号生效。

## 第一次拨号

`↑` 打开 iFruit → 联系人 → Codex → 拨号。接通后先问「现在游戏里几点？」。

- 「给我一台白色原版 Sultan，车牌 ABC 空格 1234，整车无敌，引擎和避震改满，直接让我上驾驶位。然后把时间调到晚上七点，天气调晴。」
- 「把刚才那台车改成蓝色，再帮我开到地图标记点。」需要先在游戏地图设标点。
- 「告诉我 PC 怎么打开导演模式。」会查询本地手册和知识索引，解释游戏操作。
- 「帮我查一个 Mod 的出处，找到以后打给我。」挂断后保持故事模式自由活动，等游戏来电。后台查找产生的本机安装请求见 [Mod 安装手册](../MOD-INSTALL.md)。

Codex 会在同一通电话追踪上一辆车或刚召唤的 NPC。配置和车型可用性按动作回执为准。[完整口令](PLAYBOOK.md) · [后台动作](ACTIONS.md) · [F3 对照](F3.md)

通话音频会发给 Codex 服务。选装 Model 3 时，车机唤醒只在游戏前台且坐在该车型内运行。可按 [车机语音设置](MODEL3.md#语音) 关闭唤醒。

## 游戏知识资料

仓库包含中文本地入门索引。扩充索引可自己下载 [FiveM 默认键位](https://github.com/citizenfx/fivem-docs/blob/master/content/docs/game-references/controls.md)、[区域表](https://github.com/citizenfx/fivem-docs/blob/master/content/docs/game-references/zones.md) 和 [DurtyFree 数据](https://github.com/DurtyFree/gta-v-data-dumps) 的 `peds.json`、`vehicles.json`、`weapons.json`。把五个对应文件放入同一目录，运行 `python docs/build_gta_index.py <资料目录>`，下次通话加载本地生成的 `docs/gta-index.json`。
