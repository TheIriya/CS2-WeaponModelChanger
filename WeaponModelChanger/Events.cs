using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

public static class Events
{
    private static Plugin Instance => Plugin.Instance;

    public static void Register()
    {
        try
        {
            Instance.AddCommandListener("drop", OnDropCommand, HookMode.Pre);
            Instance.AddCommandListener("give", OnGiveCommand, HookMode.Post);
            Instance.AddCommandListener("css_give", OnGiveCommand, HookMode.Post);
            Instance.AddCommandListener("sm_give", OnGiveCommand, HookMode.Post);
            Instance.RegisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
            Instance.RegisterEventHandler<EventItemPickup>(OnItemPickup);
            Instance.RegisterEventHandler<EventItemEquip>(OnItemEquip);
            Instance.RegisterEventHandler<EventRoundStart>(OnRoundStart);
            Instance.RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
            Instance.RegisterListener<Listeners.OnMapStart>(OnMapStart);
            // 功能1：服务端资源清单登记（1.x/2.0.0 一直空着的钩子，皮肤模型从未进清单）
            Instance.RegisterListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] 注册失败 {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static void Unregister()
    {
        try
        {
            Instance.RemoveCommandListener("drop", OnDropCommand, HookMode.Pre);
            Instance.RemoveCommandListener("give", OnGiveCommand, HookMode.Post);
            Instance.RemoveCommandListener("css_give", OnGiveCommand, HookMode.Post);
            Instance.RemoveCommandListener("sm_give", OnGiveCommand, HookMode.Post);
            Instance.DeregisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
            Instance.DeregisterEventHandler<EventItemPickup>(OnItemPickup);
            Instance.DeregisterEventHandler<EventItemEquip>(OnItemEquip);
            Instance.DeregisterEventHandler<EventRoundStart>(OnRoundStart);
            Instance.DeregisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
            Instance.RemoveListener<Listeners.OnMapStart>(OnMapStart);
            Instance.RemoveListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] 注销失败 {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static HookResult OnDropCommand(CCSPlayerController? player, CommandInfo command)
    {
        try
        {
            if (Players.IsHuman(player))
                Weapons.MarkActiveWeaponDropped(player);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] 标记丢弃武器异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    private static HookResult OnGiveCommand(CCSPlayerController? player, CommandInfo command)
    {
        try
        {
            // GiveNamedItem 之后不一定立即触发 item_pickup。对发起者和当前在线玩家
            // 做短时间复核，覆盖管理员给自己或给目标玩家发枪的两种情况。
            if (Players.IsHuman(player))
            {
                Weapons.ScheduleApply(player, 0.2f);
                Weapons.ScheduleApply(player, 0.8f);
                Weapons.ScheduleApply(player, 1.6f);
                return HookResult.Continue;
            }

            foreach (var target in Utilities.GetPlayers())
            {
                if (!Players.IsHuman(target)) continue;
                Weapons.ScheduleApply(target, 0.2f);
                Weapons.ScheduleApply(target, 0.8f);
                Weapons.ScheduleApply(target, 1.6f);
            }
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] 发枪后复核异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    private static void OnMapStart(string mapName)
    {
        try
        {
            // v2.0.3：换图后实体全部重建，清空全部缓存状态（含"本次连接已强制刷新"标记）
            Weapons.ClearState();
            Database.PlayerSkinCache.Clear();
            Utils.Debug($"[Events] 地图开始 {mapName}，已清空换装状态");
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnMapStart 异常 {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 功能1：服务端资源清单登记（地图加载/服务端首次启动时触发）。
    ///
    /// 背景：客户端 console.log 实测报
    /// "RESOURCE_TYPE_MODEL resource ... requested but not resident (Missing from a manifest?)"
    /// —— 皮肤模型在两边 VPK 里都完整存在，但从未被登记进服务端资源清单。
    /// 1.x 沿袭下来的这个钩子一直是**空函数**，这里补上真正的登记逻辑。
    ///
    /// 路径格式：与 vdata 的 m_szWorldModel 完全一致 —— 带 .vmdl 扩展名、不带 _c
    /// （实测 resourceinfo 依赖项即显示为 weapons/models/glock_doro/glock_doro.vmdl）。
    /// </summary>
    private static void OnServerPrecacheResources(ResourceManifest? manifest)
    {
        var ok = 0;
        var failed = 0;

        try
        {
            if (manifest == null)
            {
                Utils.LogError("[Precache] manifest 为空，跳过资源登记");
                return;
            }

            foreach (var path in SkinModelPaths.AllModelPaths)
            {
                try
                {
                    manifest.AddResource(path);
                    ok++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Utils.LogError($"[Precache] 登记资源失败 {path} {ex.GetType().Name}: {ex.Message}");
                }
            }

            if (failed > 0)
                Utils.LogError($"[Precache] 资源清单登记完成：成功 {ok} 条，失败 {failed} 条（共 {SkinModelPaths.ModelPathCount} 条去重模型）");
            else
                Utils.Debug($"[Precache] 已向服务端资源清单登记皮肤模型 {ok} 条（{SkinModelPaths.SkinCount} 个皮肤 / {SkinModelPaths.ModelPathCount} 条去重路径）");
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Precache] OnServerPrecacheResources 异常 {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>出生：读库 + 延时应用（此时武器还没发到手里，所以必须延后）。</summary>
    private static HookResult OnPlayerSpawn(EventPlayerSpawn @event, GameEventInfo info)
    {
        try
        {
            var player = @event.Userid;
            if (!Players.IsHuman(player)) return HookResult.Continue;

            var controller = player!;
            var steamId = controller.SteamID;
            Database.LoadPlayerSkins(steamId);

            // 本次地图首次出生时先让第一人称刀模型完成初始化，再应用刀皮肤。
            Weapons.DeferInitialKnifeApply(controller, 5.0f);

            // 多次尝试覆盖"武器还没到手"或 ChangeSubclass 尚未落地的时间差。
            Weapons.ScheduleApply(controller, 0.5f);
            Weapons.ScheduleApply(controller, 1.5f);
            Weapons.ScheduleApply(controller, 3.0f);
            Weapons.ScheduleApply(controller, 5.0f);

            // v2.0.3：进服后强制刷新一次子类（制造真实的子类变更事件，让客户端重新解析模型）。
            // 修复"退出重进后皮肤/匕首模型不加载，死后下一回合才恢复"。
            if (Plugin.Instance.Config.ForceModelRefresh)
            {
                var delay = Plugin.Instance.Config.ForceRefreshDelay;
                // 让首次刀皮肤应用完成，再执行一次连接级强制刷新。
                if (delay < 8.0f) delay = 8.0f;

                Plugin.Instance.AddTimer(delay, () =>
                {
                    try
                    {
                        var target = Players.FromSteamId(steamId);
                        if (target != null) Weapons.ForceRefreshAll(target);
                    }
                    catch (Exception ex)
                    {
                        Utils.LogError($"[Events] 强制刷新异常 {ex.GetType().Name}: {ex.Message}");
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnPlayerSpawn 异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    /// <summary>拾到武器：稍后应用（只对玩家真正持有的武器动手）。</summary>
    private static HookResult OnItemPickup(EventItemPickup @event, GameEventInfo info)
    {
        try
        {
            var player = @event.Userid;
            if (!Players.IsHuman(player)) return HookResult.Continue;

            Weapons.ScheduleApply(player, 0.1f);
            Weapons.ScheduleApply(player, 0.5f);
            Weapons.ScheduleApply(player, 1.0f);
            Weapons.ScheduleApply(player, 2.0f);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnItemPickup 异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    /// <summary>
    /// 切换/拿出武器：重新核对子类。
    ///
    /// v2.0.3 新增。用户报的"重进游戏后匕首模型没加载，但切刀动作已经是新模型的"
    /// 属句柄复用导致的缓存误判（见 Weapons.Applied 注释）。玩家每次掏出武器都是一次
    /// 天然的复核时机：这里延迟一点点再比对实体真实 token，不一致就当场补上，
    /// 不用等到下一回合实体重建。
    /// </summary>
    private static HookResult OnItemEquip(EventItemEquip @event, GameEventInfo info)
    {
        try
        {
            var player = @event.Userid;
            if (!Players.IsHuman(player)) return HookResult.Continue;

            // GiveNamedItem/换武器后实体和 VData 可能还没初始化完成，分三次复核。
            Weapons.ScheduleApply(player, 0.1f);
            Weapons.ScheduleApply(player, 0.5f);
            Weapons.ScheduleApply(player, 1.0f);
            Weapons.ScheduleApply(player, 2.0f);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnItemEquip 异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    private static HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
    {
        try
        {
            // 新回合武器会重新发放，延后统一补一遍
            Server.NextWorldUpdate(() =>
            {
                try
                {
                    foreach (var player in Utilities.GetPlayers())
                    {
                        if (!Players.IsHuman(player)) continue;
                        Weapons.ScheduleApply(player, 0.75f);
                        Weapons.ScheduleApply(player, 2.0f);
                    }
                }
                catch (Exception ex)
                {
                    Utils.LogError($"[Events] 回合开始补应用异常 {ex.GetType().Name}: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnRoundStart 异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }

    private static HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        try
        {
            var player = @event.Userid;
            if (player == null) return HookResult.Continue;

            var steamId = player.SteamID;
            Database.OnPlayerDisconnect(steamId);
            Weapons.OnPlayerDisconnected(steamId);
        }
        catch (Exception ex)
        {
            Utils.LogError($"[Events] OnPlayerDisconnect 异常 {ex.GetType().Name}: {ex.Message}");
        }

        return HookResult.Continue;
    }
}
