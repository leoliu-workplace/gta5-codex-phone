# GTA 手机可执行的全部后台动作

本版本列出 116 个动作。每组指令最多 8 步。桌面 Codex 可用项目 Python 运行 control.py reference actions 动作名读取单项。

| 动作 | 参数和限制 |
| --- | --- |
| `status` | 检查故事模式、玩家和车辆状态。 |
| `drift_assist` | 开启或关闭 BRZ 和 GR86 的单机漂移反打辅助。必须传 enabled=true 或 false。玩家说开启漂移辅助、开启自动反打或关闭漂移辅助时使用。开启后可挂断，在这两台车上驾驶并侧滑时辅助转向。 |
| `drift_assist_status` | 查询 BRZ 和 GR86 漂移反打辅助的开关、当前车型以及是否正在介入。 |
| `end` | 用户明确要求挂断时结束电话。 |
| `script_reload` | 用户明确要求时安排热重载当前安装好的 .NET 游戏脚本。挂机后等游戏空闲才执行，不会退出 GTA。返回排队后不要宣称已完成。 |
| `script_reload_status` | 查询后台热重载进度及同一 GTA 进程中游戏桥重新上线的回执。 |
| `cheat` | 执行 GTA 传承版故事模式秘籍。text=fire_ammo 火焰弹、explosive_ammo 爆炸弹、explosive_melee 爆炸近战、low_grip 当前汽车低抓地，四项需传 enabled。火焰弹和爆炸弹互斥。单次秘籍 health_armor 生命和护甲加满、weapon_kit 基础武器套装、parachute 降落伞、recharge_ability 补满特殊能力。cheat_status 查询本组开关，clear_effects 关闭本组持续效果。 |
| `explode_vehicles` | GTA 单机附近普通车辆爆炸。text=nearest 选择最近一辆（value 默认 30 米），text=area 按明确的 value 米数选多辆（范围 5–100 米，index 可指定上限 1–12）。enabled=false 只预览，enabled=true 仅用于玩家明确下令引爆。排除玩家当前车辆和任务实体。 |
| `spawn` | 召唤指定车辆。model=已装车型代码或原版代码。可同时填 color=六位 RGB、plate_text=1 到 8 位车牌、vehicle_god=true、engine_max=true、suspension_max=true、performance_max=true（全性能）和 enabled=true（直接上车）。同一车的要求一起传。 |
| `spawn_random` | 召唤随机原版道路车辆。无车型的‘给我一台车’可用。支持 spawn 的全部改车参数，model 留空。 |
| `color` | 改车身颜色。color=六位 RGB，text=primary（默认）或 secondary。 |
| `plate` | 改车牌。text=1 到 8 个英文字母、数字或空格。value 可选样式编号 0 到 12，可用 vehicle_info 查看结果。 |
| `repair` | 修车，恢复车况。 |
| `wash` | 洗车。 |
| `flip` | 把车扶正。 |
| `vehicle_god` | 车辆无敌。enabled=true 开，false 关。 |
| `engine` | 发动机开关。enabled=true 开，false 关。 |
| `lock` | 锁车或解锁。enabled=true 锁，false 解锁。 |
| `siren` | 警笛开关。enabled=true 开，false 关。 |
| `vehicle_doors` | 开启或关闭车门、引擎盖、后备箱。text=all、front_left、front_right、rear_left、rear_right、hood、trunk。enabled=true 开，false 关。 |
| `vehicle_lights` | 转向灯或双闪。text=left、right、hazard，enabled=true 开，false 关。 |
| `vehicle_info` | 读当前可操作车辆的车型、车牌、涂装和现有改件。text 可填槽位英文名，查询该槽位的编号和可用数量。 |
| `vehicle_mod` | 装或拆一个可用改件。text=槽位英文名，如 Spoilers、FrontBumper、RearBumper、Exhaust、Hood、Engine、Brakes、Transmission、Suspension、Armor、FrontWheel、Seats、SteeringWheels；value=从 0 开始的编号，-1 恢复原厂。可先 vehicle_info。 |
| `vehicle_toggle_mod` | 切换升级。text=Turbo、TireSmoke、XenonHeadlights、SubWoofer、Hydraulics 或 Nitrous。enabled=true 开，false 关。 |
| `vehicle_max` | 把发动机、刹车、变速箱、悬挂和护甲升到该车当前可用最高档，并开启涡轮。 |
| `livery` | 换涂装。value=从 0 开始的涂装索引，-1 移除。可先 vehicle_info。 |
| `wheel_type` | 换轮毂系列。text=Sport、Muscle、Lowrider、SUV、Offroad、Tuner、BikeWheels、HighEnd、BennysOriginals、BennysBespoke、OpenWheel、Street、Track 或 Stock。随后用 FrontWheel、RearWheel 换具体款式。 |
| `window_tint` | 改车窗贴膜。text=None、PureBlack、DarkSmoke、LightSmoke、Stock、Limo 或 Green。 |
| `vehicle_neon` | 设置四侧底盘霓虹灯。enabled=开启或关闭，color=可选六位 RGB。 |
| `vehicle_style_color` | 调轮毂、珠光、内饰、仪表台或轮胎烟雾颜色。text=rim、pearlescent、trim、dashboard 时 value=游戏色号 0–159，text=tire_smoke 时用 color=六位 RGB。 |
| `vehicle_speed` | 设置当前车辆速度。value=千米每小时 0–250，0 为停车。 |
| `seat` | 切换座位。value=-1 驾驶位，0 副驾，1 及以上是后排，从零起依车型座位数。 |
| `money` | 给主角正数故事模式现金。value=整数美元 1–1000000000。如一百万是 1000000。没有明确金额就询问。 |
| `god` | 角色无敌。enabled=true 开，false 关。 |
| `heal` | 加满角色生命。 |
| `armor` | 加护甲。value 省略表示加满，或填 0 到角色上限。 |
| `wanted` | 设置通缉星数。value=0 到 5，0 清除。 |
| `never_wanted` | 设置永不通缉。enabled=true 开，false 关。 |
| `visibility` | 角色显形或隐身。enabled=true 显形，false 隐身。 |
| `ragdoll` | 开关角色布娃娃效果。enabled=true 可摔倒，false 禁止摔倒。 |
| `unlimited_stamina` | 无限体力。enabled=true 开，false 关。 |
| `unlimited_ability` | 无限特殊能力槽。enabled=true 开，false 关。 |
| `super_jump` | 超级跳。enabled=true 开，false 关。 |
| `fast_run` | 加速奔跑。enabled=true 开，false 关。 |
| `fast_swim` | 加速游泳。enabled=true 开，false 关。 |
| `vision` | 替换视觉效果。text=normal、night、thermal。 |
| `player_model` | 切换玩家人物模型。model=已装角色名对应的模型代码或有效原版 PED 代码。更换前避免剧情任务与过场。 |
| `clothing` | 给玩家改一件衣服。text=组件英文名或编号，常用 tops=11、legs=4、shoes=6、masks=1、hair=2、accessories=7、undershirt=8。value=样式编号，index=可选纹理编号，默认 0。 target 默认玩家，选中 NPC 或保镖时可传 target=selected；只改指定角色。 |
| `clothing_info` | 查询当前模型的衣服槽当前编号和可用数量。text=可选组件名，同 clothing。 target 默认玩家，选中 NPC 或保镖时可传 target=selected；只改指定角色。 |
| `prop_clothing` | 换帽子、眼镜、耳饰、手表或手链。text=hat、glasses、ear、watch、bracelet，value=样式编号，-1 取下，index=纹理编号，默认 0。 target 默认玩家，选中 NPC 或保镖时可传 target=selected；只改指定角色。 |
| `time` | 调游戏内时间。hour=0–23，minute=0–59。晚上八点用 20:00。 |
| `time_freeze` | 冻结或恢复游戏时钟。enabled=true 冻结，false 恢复。 |
| `time_scale` | 慢动作倍率。value=整数百分比 10–100，100 恢复正常。 |
| `weather` | 即时改天气。text=extrasunny、clear、neutral、smog、foggy、overcast、clouds、clearing、rain、thunder、snow、blizzard、snowlight、xmas、halloween。enabled=true 锁天气，省略或 false 只切换。 |
| `weather_release` | 解除助手设置的天气锁，回到动态变化。 |
| `blackout` | 世界灯光停电。enabled=true 开，false 恢复。 |
| `wind` | 游戏风速。value=-1 恢复自动，0 停风，1–100 为百分比。 |
| `traffic` | 切换道路交通生成。enabled=true 正常，false 减少新车辆生成。 |
| `pedestrians` | 切换街头行人生成。enabled=true 正常，false 减少新行人生成。 |
| `hud` | 开关界面及小地图。enabled=true 显示，false 隐藏。 |
| `teleport` | 传送。text=waypoint（地图标点），或 x/y/z=明确的地图坐标。有车则带车。命名地标从本次的传送清单取坐标。 |
| `location` | 读当前位置坐标与街道。 |
| `autopilot_start` | 让当前乘坐的汽车在 GTA 单机自动开往地图标点。text=waypoint 或省略。指定位置可用 text=coordinates 及 x/y/z。value 可选目标车速（10–145 公里/小时，默认 65）。会暂时把驾驶者换到副座，到达后停驶。 若副驾已被占，会挑第一个可用乘客座；全部占用就停止启动。到站后的操作先安排 autopilot_wait。 |
| `autopilot_stop` | 停止由 Codex 启动的自动驾驶。如果玩家原来在驾座，会交还驾驶控制。 |
| `autopilot_status` | 查看自动驾驶是否开启、实时车速和距目的地的距离。 |
| `autopilot_speed` | 修改正在运行的自动驾驶速度。value=目标时速 10–145 公里，例如慢一点可用 32，默认 65，快一点可用 100。 |
| `radio` | 调游戏电台。text=游戏电台内部代码或 OFF，enabled=true 使用随身收音机，false 或省略用车载。 |
| `ped_spawn` | 生成普通行人。model=游戏 PED 代码，enabled=true 时无敌。 |
| `bodyguard` | 在故事模式自由活动时批量招募保镖。value=人数1–7（默认1），model=已核实的人物代码，可省略使用普通西装保镖，enabled=true 表示无敌。招募后用 guard_weapon 或 guard_task 的 target=new 只操作这批。 |
| `dismiss_peds` | 遣散由本次游戏脚本叫出的保镖和行人。 |
| `object_spawn` | 生成一个游戏道具。model=原版对象模型代码，enabled=true 固定在地面。 |
| `object_clone` | 在玩家前方复制上个道具的模型与朝向。 |
| `object_visible` | 上个道具显形或隐藏。enabled=true 显形，false 隐藏。 |
| `object_freeze` | 固定或释放上个道具。enabled=true 固定，false 释放。 |
| `object_move` | 移动上个道具。x/y/z=目标地图坐标。 |
| `object_delete` | 删除助手上次生成的一个道具。 |
| `animation` | 播放游戏动画。model=动画字典，text=动作名，enabled=true 循环播放。没有有效字典与动作名时不要猜。 |
| `animation_stop` | 结束助手触发的角色动画。 |
| `weapon_give` | 给角色一件游戏武器。model=WEAPON_ 开头的武器代码，value=可选弹药数 0–9999，默认 120。 |
| `weapon_ammo` | 给角色当前武器设置弹药。value=0–9999。 |
| `weapon_remove` | 移除一个游戏武器。model=WEAPON_ 开头的代码，或明确要求全部时 model=all。 |
| `infinite_ammo` | 当前角色无限弹匣，无需换弹。enabled=true 开，false 关。 |
| `npc_select` | 选中游戏 NPC。target=nearest、nearest_woman、last（上个召唤）、selected 或 companion。找附近的人可传 value=3–35 米及经核实的 model。不会选中原版任务人物。 |
| `npc_status` | 查询当前选中的 NPC 和约会同伴，以及同伴是否在车内。 |
| `npc_companion` | 把 NPC 设成约会同伴并让她跟随。玩家说让这个 NPC 做我女朋友时用 enabled=true，target=selected、nearest_woman、last 或 nearest。若省略，优先已选中的 NPC，再找附近女性。enabled=false 解除同伴。 |
| `npc_task` | 让 NPC 执行动作。target=selected、nearest、nearest_woman、last、companion 或 all_spawned。说「女朋友」「同伴」指 target=companion。text=follow（跟随）、wait（等候）、ride（上乘客座）、leave（下车）、look、wander、hands_up、walk_to（x/y/z）、flee、cancel、phone、dance、cheer、sit、relax、coffee、smoke、photos。ride 可传 index=0 副驾或其他有效乘客位，省略优先副驾。 舞蹈要真实播放后才回执，value 可指定需持续的秒数0–15，默认2秒。npc_ref、car_ref 可引用同通电话中的对象。 |
| `npc_option` | 设置指定 NPC 属性。target 同 npc_task 的单人物目标。text=god 或 drop_weapon 传 enabled；text=health 或 money 传整数 value。 freeze 原地冻结、visible 显隐传 enabled；heading 转向用 value=0–359；ragdoll 倒地用 value=100–5000 毫秒。 |
| `npc_animation` | 给指定 NPC 播放已核实的游戏动画。target 同 npc_task 的单人物目标，model=动作字典，text=动作名，enabled=true 循环。 |
| `player_option` | 角色扩展选项。text=police_ignore、everyone_ignore、dispatch、stealth、collision 传 enabled。wanted_limit 传 value=0–5。collision 只适用于自由活动中步行。 seatbelt 传 enabled；weapon_damage 用 value=10–500 百分比，enabled=false 恢复默认；clean 去除血迹和水渍。 wanted_freeze 冻结当前星数与 helmet 自动戴盔传 enabled；parachute 装备备用伞；parachute_tint 和 parachute_reserve_tint 的 value 为颜色0–13；parachute_smoke 用 color=RGB 或 enabled=false 关闭。 |
| `vehicle_option` | 车况及附件。text=condition 查询车辆状态；engine_health、body_health、tank_health 的 value=0–1000；dirt=0–15；tyres_can_burst 或 alarm 传 enabled；extras 列出附件；extra 传 value=附件号与 enabled；window 传 value=0–3 与 enabled=true 降下或 false 升起；horn 传毫秒；lights_mode 传 0 默认、1 关或 2 开。 bullet_proof、fire_proof、collision_proof、explosion_proof、melee_proof、visual_damage、wheels_break、doors_break、radio_enabled、handbrake、stolen、roof（true 合上）用 enabled。 despawn 只移除助手最近召唤且无人乘坐的车辆。 interior_light 车内灯、keep_engine 离车保持引擎传 enabled；rotate 转向 value=-360～360 度；tyres 列出车型可用轮胎与实际状态，tyre 的 value 为刚查到的编号，enabled=true 修补、false 爆胎；neon_side value=0左/1右/2前/3后，enabled 开关。 |
| `vehicle_power` | 当前驾驶车辆动力倍率。value=20–180（百分比），enabled=false 关闭助手的动力倍率。 |
| `vehicle_cruise` | 当前手动驾驶汽车巡航。enabled=true 和 value=10–145 公里每小时，enabled=false 关闭。刹车、手刹和换座会退出。 |
| `mission_status` | 查询游戏是否报告活动剧情任务。 |
| `waypoint` | 设置地图导航标点，x/y/z 必须为明确坐标。enabled=false 清除标点。 |
| `time_mode` | 游戏时钟同步。text=system 同步电脑时间、realtime 按真实时间速度走时、normal 恢复游戏默认速度。 |
| `time_weekday` | 设置游戏星期。value=0 星期日，1–6 星期一至星期六。 |
| `object_transform` | 操作上个道具。text=status 查询；rotate 用 x/y/z 表示三轴角度；attach_player 或 attach_vehicle 可用 x/y/z 表示偏移；detach 解除附着。 |
| `weapon_option` | 当前持有游戏武器的细项。text=status 查询；tint 设 value=染色号；infinite_reserve 用 enabled；component 用已核实的 model=COMPONENT_ 游戏组件代码与 enabled。 target=selected 可查或改选中 NPC/保镖的武器颜色及组件。保镖的无限弹药用 guard_weapon。 visible 显隐，suppressor 消音器、scope 瞄具、flashlight 手电、clip 弹匣均传 enabled；瞄具或弹匣可以用 value=对应类型下的组件编号。 |
| `preset_save` | 保存命名语音预设。model=vehicle 车辆、outfit 衣着、scene 助手生成的场景道具、location 地点、weapons 武器、animation 玩家动作；text=名称。仅玩家明示覆盖同名时设 enabled=true。 |
| `preset_list` | 列出已保存的后台语音预设。model=vehicle、outfit、scene、location、weapons 或 animation。text 可填筛选词。 |
| `preset_load` | 载入命名语音预设。model 与 preset_save 一致，text=名称。车辆默认召唤到附近，enabled=true 上车，target=original 使用保存位置。地点默认传送，target=waypoint 只设置导航。场景默认按原位加载，target=nearby 放到附近。武器预设补入装备。 |
| `teleport_slot` | 使用本机 F3 传送槽。value=1–90，或 text=完整槽名或 TeleportXSlotY。target=waypoint 只设置地图导航，其他情况传送。优先用明确编号或唯一名称。 |
| `doom_event` | GTA 单机毁灭博士反派事件。召唤毁灭博士毁坏附近街头车辆时传 enabled=true，value 可选持续 15–90 秒，默认 45。需要独立 add-on 模型 drdoom 已加载；说结束毁灭博士事件传 enabled=false。剧情任务中不能启动。 |
| `doom_duel` | GTA 单机毁灭博士超能力首领战。玩家要求与毁灭博士打、让他用超能力攻击我、开启毁灭博士首领战时传 enabled=true，value 可选 30–300 秒，默认 180。毁灭博士会追击，使用可躲避的能量束和冲击波，也会破坏街头车辆。只能在故事模式室外自由活动时启动，可被击败。说结束毁灭博士首领战时传 enabled=false。 |
| `doom_status` | 查询毁灭博士街区事件或超能力首领战的状态。首领战显示剩余时间、首领生命、释放次数、命中玩家次数和攻击街头车辆数。 |
| `guard_status` | 查助手保镖编号、生命、护甲、武器、是否在车内和无限弹药状态。target=all（默认）、new（最近一批）、last（最后一个）或编号字符串。 |
| `guard_weapon` | 给指定保镖分配武器。target=all、new、last 或编号字符串。text=give（指定 model=WEAPON_…）、random（每人一把随机）、remove（model=武器或 all）、select（model=武器）、ammo（model=武器或 all）、infinite_reserve（无限备用弹药，仍换弹）、infinite_clip（无限弹匣）。弹药可用 value=0–9999 默认120。give/random 默认立即装备，enabled=false 仅发放。无限开关必须传 enabled。 |
| `guard_option` | 设置保镖属性，target=all、new、last 或编号字符串。text=god、blip、drop_weapon、driveby、critical_hits 时传 enabled；health 用 value=1–1000；armor 用 value=0–100 默认100；money 用 value=0–100000。 |
| `guard_task` | 给保镖安排任务，target=all、new、last 或编号字符串。text=follow、defend、wait、recall（召回到身边）、dismiss、cancel、fight（对已选中的队外NPC）、hands_up、look、flee、wander、walk_to（x/y/z），或 phone/dance/cheer/sit/relax/coffee/smoke/photos。board/leave 上下车，单人可用 index=0 副驾、-1 司机或指定乘客位。drive 选一名在驾驶位的保镖开到标点，value=时速10–145，index=0正常/1稳妥/2快/3路况绕行。select 选单名保镖供原有 NPC 动作继续使用。 舞蹈要确认播放。board 可用 car_ref 指定本通电话里召唤的车辆。 |
| `weapon_all` | 玩家自己的全体已持有武器操作。text=infinite_reserve 并传 enabled=true/false（全武器无限备弹，会覆盖后来拾取或获得的武器，仍需换弹）；infinite_clip 并传 enabled（无需换弹）；refill 给所有持有武器补弹，value 省略则补到上限；give 仅用户明确要求给全武器时用；status 查全武器模式；list 看库存；select 并传 model=武器代码切换。 |
| `trainer_overlay` | 开关后台生成的游戏屏幕信息。text=speed 车速、coords 坐标、health 生命护甲、clock 游戏时钟、all 全部、status 查询。开关传 enabled=true/false，不打开 F3 菜单。 |
| `f3_config` | 后台读写本机原 F3 配置。text=list/read，target=Defaults、BodyGuards 或 KeyBindings，model=关键词或确切键名。只有明确要求设置 F3 默认值时用 text=write、target=Defaults 或 BodyGuards、model=确切键名、value=数字，改动由 F3 下次启动读取。只有明确要覆盖某个 F3 传送槽时用 text=save_teleport 和 index=1–90，原槽名保留。 |
| `autopilot_wait` | 等待指定自动驾驶行程真实到站停车。trip_ref=last_trip 或已记住行程别名，value 可选等待5–300秒，默认120秒。等成功回执后才执行到站后的动作。 |
| `world_effect` | 施加附加场景滤镜。text=timecycle，model=NG_filmic01、MP_Bull_tost 或 hud_def_blur；enabled=false 清除助手施加的滤镜。 text=time_shift 可前进或回退时间，value=-1440 至 1440 分钟。 |
| `walk_style` | 切换玩家或指定 NPC 的步态。默认玩家。可用 npc_ref 引用刚召唤的 NPC。text=casual 休闲、brave 昂首、injured 跛行、crouched 蹲行、drunk 微醉、posh 优雅、reset 恢复。 |
| `object_select` | 选接下来要管理的助手道具。text=list 显示道具编号与坐标，或 value 指定刚查到的道具编号。选中后现有道具命令操作该道具。 用 index=1 起分页，每页最多20件。 |
