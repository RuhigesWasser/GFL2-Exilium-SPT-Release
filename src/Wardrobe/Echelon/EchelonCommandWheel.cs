using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.InputSystem;
using EFT.UI.Gestures;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    internal sealed partial class EchelonRaidManager
    {
        private bool wheelOpen;
        private EchelonTarget? wheelTarget;
        private int wheelSeatCursor;
        private int wheelFixedSeatMask;
        private EchelonMemberState wheelFixedMember;
        private Vector2 wheelPointer;
        private float wheelSwallowMouseUpUntil;
        private bool wheelHoldActive;
        private GamePlayerOwner wheelHoldOwner;
        private float wheelHoldTriggerAt;
        private readonly ConfigEntry<bool> voiceAlertsEnemiesConfig;
        private readonly ConfigEntry<float> commandWheelHoldSecondsConfig;
        private static readonly EftFieldBinding gesturesQuickPanelPlayerField =
            EftFieldBinding.Bind(typeof(GesturesQuickPanel), "_player");

        private static readonly string[] TargetNames = { "常规全队", "尖兵", "特种", "强制全员", "防卫", "医疗" };

        private struct WheelLevel1Option
        {
            public readonly EchelonTarget Target;
            public readonly string Label;
            public readonly int FixedSeatMask;
            public readonly EchelonMemberState FixedMember;

            public WheelLevel1Option(EchelonTarget target, string label, int fixedSeatMask = 0, EchelonMemberState fixedMember = null)
            {
                Target = target;
                Label = label;
                FixedSeatMask = fixedSeatMask;
                FixedMember = fixedMember;
            }
        }

        private List<WheelLevel1Option> BuildLevel1Options()
        {
            var list = new List<WheelLevel1Option>(6);
            if (EchelonRuntime.ResolveRole != null)
            {
                for (int i = 0; i < TargetNames.Length; i++)
                    list.Add(new WheelLevel1Option((EchelonTarget)i, TargetNames[i]));
                return list;
            }

            // Standalone / Demo mode (no class roles): expose only active targets + direct single-doll sectors.
            list.Add(new WheelLevel1Option(EchelonTarget.Squad, "常规全队"));
            list.Add(new WheelLevel1Option(EchelonTarget.Everyone, "强制全员"));
            var members = EchelonRuntime.ActiveMembers;
            int aliveCount = 0;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m != null && m.IsAlive && !m.IsDowned) aliveCount++;
            }
            if (aliveCount >= 2)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null || !m.IsAlive || m.IsDowned) continue;
                    string nick = string.IsNullOrEmpty(m.Nickname) ? (ExiliumLanguage.Choice("队员 #", "Unit #") + m.Seat) : ExiliumLanguage.Display(m.Nickname);
                    list.Add(new WheelLevel1Option(EchelonTarget.Everyone, $"0{m.Seat} · {nick}", 1 << (m.Seat - 1), m));
                }
            }
            return list;
        }

        private List<EchelonWheelAction> BuildCurrentWheelActions(EchelonTarget target, EchelonMemberState singleMember)
        {
            bool standalone = EchelonRuntime.ResolveRole == null;
            EchelonRole singleRole = singleMember != null ? EchelonRuntime.RoleOf(singleMember) : EchelonRole.Unknown;
            bool hasSniper = false;
            bool hasMelee = false;
            bool hasActiveOverwatch = false;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned) continue;
                var role = EchelonRuntime.RoleOf(m);
                if (role == EchelonRole.Sniper)
                {
                    hasSniper = true;
                    if (m.Lock == EchelonLock.SniperOverwatch) hasActiveOverwatch = true;
                }
                else if (role == EchelonRole.Melee)
                {
                    hasMelee = true;
                }
            }
            return EchelonOrders.BuildWheelActions(target, singleRole, hasSniper, hasMelee, hasActiveOverwatch, standalone);
        }

        // Virtual pointer, with clockwise sectors starting at twelve o'clock. The center cancels.
        private int WheelSelection(int count)
        {
            if (wheelPointer.sqrMagnitude < 0.04f) return -1;
            float angle = Mathf.Atan2(wheelPointer.x, wheelPointer.y);
            return (Mathf.FloorToInt(angle * count / (2f * Mathf.PI) + 0.5f) + count) % count;
        }

        private void CloseCommandWheel()
        {
            wheelOpen = false;
            wheelTarget = null;
            wheelSeatCursor = 0;
            wheelFixedSeatMask = 0;
            wheelFixedMember = null;
            wheelPinnedProfile501 = null;
            wheelPointer = Vector2.zero;
            wheelHoldActive = false;
            wheelHoldOwner = null;
        }

        private System.Collections.Generic.List<EchelonMemberState> CollectWheelRoleCandidates(EchelonTarget target)
        {
            var list = new System.Collections.Generic.List<EchelonMemberState>(4);
            if (wheelFixedSeatMask != 0) return list;
            if (EchelonRuntime.ResolveRole != null && (target == EchelonTarget.Squad || target == EchelonTarget.Everyone))
                return list;
            int mask = EchelonRuntime.SelectSeats(target);
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                if (m != null && m.IsAlive && !m.IsDowned && (mask & (1 << (m.Seat - 1))) != 0)
                    list.Add(m);
            }
            return list;
        }

        // The index in a role list changes when another member joins, falls or revives.
        // Pin the selected instance and original seat. Zero only means an intentional group.
        private string wheelPinnedProfile501;

        private bool TryResolveWheelSelection501(EchelonTarget target, out EchelonMemberState singleMember, out int mask)
        {
            singleMember = null;
            mask = 0;
            if (wheelFixedSeatMask == 0 && wheelSeatCursor == 0) return true;
            var pinned = wheelFixedMember;
            if (pinned == null || pinned.Seat < 1 || pinned.Seat > WardrobeAssignments.EscortSeats ||
                pinned.ProfileId != wheelPinnedProfile501) return false;

            int bit = 1 << (pinned.Seat - 1);
            if (wheelFixedSeatMask != 0 ? bit != wheelFixedSeatMask : pinned.Seat != wheelSeatCursor)
                return false;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                if (!ReferenceEquals(members[i], pinned)) continue;
                if (!pinned.IsAlive || pinned.IsDowned ||
                    !EchelonOrders.AcceptsOrder(EchelonRuntime.RoleOf(pinned), pinned.Lock, target, false, EchelonRuntime.ResolveRole == null))
                    return false;
                singleMember = pinned;
                mask = bit;
                return true;
            }
            return false;
        }

        private static string WheelMemberLabel501(EchelonMemberState member) =>
            $"{member.Seat:00} · {ExiliumLanguage.Display(member.Nickname ?? string.Empty)}";

        private void CycleWheelSeatCursor(int delta)
        {
            if (delta == 0 || !wheelTarget.HasValue || wheelFixedSeatMask != 0) return;
            var candidates = CollectWheelRoleCandidates(wheelTarget.Value);
            if (candidates.Count == 0) return;
            if (!TryResolveWheelSelection501(wheelTarget.Value, out var pinned, out _))
            {
                // Only an explicit scroll may replace a lost selection. Walk from the
                // original seat in the requested direction, skipping the group sector.
                // A new occupant of the same seat is last after wrapping.
                int best = WardrobeAssignments.EscortSeats + 1;
                foreach (var candidate in candidates)
                {
                    int distance = delta > 0 ? candidate.Seat - wheelSeatCursor : wheelSeatCursor - candidate.Seat;
                    if (distance <= 0) distance += WardrobeAssignments.EscortSeats;
                    if (distance >= best) continue;
                    best = distance;
                    wheelFixedMember = candidate;
                }
            }
            else
            {
                if (candidates.Count < 2 && pinned == null) return;
                int index = pinned == null ? 0 : candidates.IndexOf(pinned) + 1;
                if (pinned != null && index == 0) return;
                int total = candidates.Count + 1;
                int next = (index + delta + total) % total;
                wheelFixedMember = next == 0 ? null : candidates[next - 1];
            }
            wheelPinnedProfile501 = wheelFixedMember?.ProfileId;
            wheelSeatCursor = wheelFixedMember?.Seat ?? 0;
        }

        private bool CanOpenCommandWheel(Player player)
        {
            return player != null &&
                   EchelonRuntime.ActiveMembers.Count > 0 &&
                   !EchelonRuntime.IsCommanderDowned &&
                   Application.isFocused &&
                   !player.IsInventoryOpened &&
                   !WardrobeUI.IsBlockingInput() &&
                   (!Cursor.visible || Cursor.lockState == CursorLockMode.Locked);
        }

        private static float ResolveMumbleDropdownHoldSeconds(GamePlayerOwner owner)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager != null && main != null && owner != null &&
                    WardrobeIl2CppCompat.SameNative(owner.Player, main) &&
                    manager.CanOpenCommandWheel(main) &&
                    manager.commandWheelHoldSecondsConfig != null)
                {
                    return Mathf.Clamp(manager.commandWheelHoldSecondsConfig.Value, 0.08f, 0.35f);
                }
            }
            catch { }
            return 0.2f;
        }

        private static IEnumerable<CodeInstruction> TranspileMumbleDropdown(IEnumerable<CodeInstruction> instructions)
        {
            var resolver = AccessTools.Method(typeof(EchelonRaidManager), nameof(ResolveMumbleDropdownHoldSeconds));
            bool patched = false;
            foreach (var inst in instructions)
            {
                if (!patched && inst.opcode == OpCodes.Ldc_R4 && inst.operand is float f && Mathf.Approximately(f, 0.2f))
                {
                    patched = true;
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(inst);
                    yield return new CodeInstruction(OpCodes.Call, resolver);
                    continue;
                }
                yield return inst;
            }
        }

        /// <summary>
        /// Scheme A Hold-Y Hijack: replaces EFT's native MumbleDropdown (hold Y >= 0.2s) with the 6-way tactical
        /// command wheel whenever escort dolls are deployed. Single-tap Y (QuickMumbleStart) and double-tap Y
        /// (GesturesMenu / F1-F12 binds) remain 100% vanilla, and solo raids fall through to vanilla dropdown.
        /// </summary>
        private static bool OnGesturesShowDropdownPrefix(GesturesQuickPanel __instance)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager == null || main == null) return true;
                var panelPlayer = Gfl2Cast.As<Player>(gesturesQuickPanelPlayerField?.GetValue(__instance));
                if (panelPlayer != null && !WardrobeIl2CppCompat.SameNative(panelPlayer, main)) return true;
                if (!manager.CanOpenCommandWheel(main)) return true;

                manager.wheelOpen = true;
                manager.wheelTarget = null;
                manager.wheelSeatCursor = 0;
                manager.wheelFixedSeatMask = 0;
                manager.wheelFixedMember = null;
                manager.wheelPinnedProfile501 = null;
                manager.wheelPointer = Vector2.zero;
                return false;
            }
            catch { }
            return true;
        }

        /// <summary>
        /// Fires when the player releases Hold-Y (`MumbleDropdownHide` -> `CloseMumbleDropdown`).
        /// Releasing inside Level 2 executes the hovered order (or cancels at center); releasing in Level 1 cancels.
        /// Always returns true so EFT's native `MumbleDropdown(false)` restores `_quickMumbleAvailable` after 0.3s,
        /// preventing an accidental QuickMumble on key-up.
        /// </summary>
        private static bool OnCloseMumbleDropdownPrefix(GamePlayerOwner __instance)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager == null || !manager.wheelOpen || main == null || !Gfl2Ref.Same(__instance?.Player, main))
                    return true;

                if (manager.wheelTarget.HasValue)
                {
                    manager.ConfirmWheelSelection(main);
                }
                else
                {
                    manager.CloseCommandWheel();
                }
            }
            catch { }
            return true;
        }

        /// <summary>
        /// SPT 5.0 IL2CPP Hold-Y Hijack: EFT 1.3.5.1 inlines GesturesQuickPanel.ShowDropdown() and
        /// GamePlayerOwner.CloseMumbleDropdown() directly into GamePlayerOwner.MumbleDropdown(bool).
        /// Hooking MumbleDropdown(bool) directly restores custom hold duration (default 0.13s), opens
        /// the 6-way tactical wheel on hold, executes/cancels on release, and leaves single-tap Y
        /// (QuickMumbleStart), double-tap Y (GesturesMenu), and solo raids 100% vanilla.
        /// </summary>
        private static bool OnMumbleDropdownPrefix(GamePlayerOwner __instance, bool __0)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager == null || main == null || __instance == null || !WardrobeIl2CppCompat.SameNative(__instance.Player, main))
                    return true;

                if (__0)
                {
                    if (!manager.CanOpenCommandWheel(main))
                    {
                        manager.wheelHoldActive = false;
                        manager.wheelHoldOwner = null;
                        return true;
                    }
                    var existingCo = __instance._dropdownCoroutine;
                    if (existingCo != null)
                    {
                        __instance.StopCoroutine(existingCo);
                        __instance._dropdownCoroutine = null;
                    }
                    float holdSeconds = manager.commandWheelHoldSecondsConfig != null
                        ? Mathf.Clamp(manager.commandWheelHoldSecondsConfig.Value, 0.08f, 0.35f)
                        : 0.13f;
                    manager.wheelHoldActive = true;
                    manager.wheelHoldOwner = __instance;
                    manager.wheelHoldTriggerAt = Time.unscaledTime + holdSeconds;
                    return false;
                }

                // Release Y (MumbleDropdown(false))
                manager.wheelHoldActive = false;
                manager.wheelHoldOwner = null;
                if (manager.wheelOpen)
                {
                    if (manager.wheelTarget.HasValue)
                    {
                        manager.ConfirmWheelSelection(main);
                    }
                    else
                    {
                        manager.CloseCommandWheel();
                    }
                }
            }
            catch { }
            return true;
        }

        private static bool OnGesturesDropdownPanelShowPrefix(GesturesDropdownPanel __instance)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager != null && main != null && (manager.wheelOpen || manager.wheelHoldActive))
                    return false;
            }
            catch { }
            return true;
        }

        private static bool OnPlayerOwnerWheelCommandPrefix(
            GamePlayerOwner __instance,
            ECommand command,
            ref InputNode.ETranslateResult __result)
        {
            try
            {
                var manager = activeInstance;
                var main = manager?.currentWorld?.MainPlayer;
                if (manager == null || main == null || !Gfl2Ref.Same(__instance?.Player, main))
                    return true;

                if (!manager.wheelOpen)
                {
                    if (Time.unscaledTime < manager.wheelSwallowMouseUpUntil &&
                        (command == ECommand.EndShooting || command == ECommand.EndAlternativeShooting))
                    {
                        __result = InputNode.ETranslateResult.Ignore;
                        return false;
                    }
                    return true;
                }

                switch (command)
                {
                    case ECommand.ToggleShooting:
                        manager.wheelSwallowMouseUpUntil = Time.unscaledTime + 0.25f;
                        manager.ConfirmWheelSelection(main);
                        __result = InputNode.ETranslateResult.Block;
                        return false;
                    case ECommand.ToggleAlternativeShooting:
                        manager.wheelSwallowMouseUpUntil = Time.unscaledTime + 0.25f;
                        if (manager.wheelTarget.HasValue)
                        {
                            manager.wheelTarget = null;
                            manager.wheelSeatCursor = 0;
                            manager.wheelFixedSeatMask = 0;
                            manager.wheelFixedMember = null;
                            manager.wheelPinnedProfile501 = null;
                            manager.wheelPointer = Vector2.zero;
                        }
                        else
                        {
                            manager.CloseCommandWheel();
                        }
                        __result = InputNode.ETranslateResult.Block;
                        return false;
                    case ECommand.ScrollNext:
                        if (manager.wheelTarget.HasValue) manager.CycleWheelSeatCursor(1);
                        __result = InputNode.ETranslateResult.Block;
                        return false;
                    case ECommand.ScrollPrevious:
                        if (manager.wheelTarget.HasValue) manager.CycleWheelSeatCursor(-1);
                        __result = InputNode.ETranslateResult.Block;
                        return false;
                    case ECommand.Escape:
                        manager.CloseCommandWheel();
                        __result = InputNode.ETranslateResult.Block;
                        return false;
                    case ECommand.EndShooting:
                    case ECommand.EndAlternativeShooting:
                    case ECommand.MumbleToggle:
                        __result = InputNode.ETranslateResult.Ignore;
                        return false;
                }
            }
            catch { }
            return true;
        }

        private void ConfirmWheelSelection(Player player)
        {
            if (!wheelTarget.HasValue)
            {
                var level1 = BuildLevel1Options();
                int choice = WheelSelection(level1.Count);
                if (choice < 0 || choice >= level1.Count)
                {
                    CloseCommandWheel();
                    return;
                }
                var picked = level1[choice];
                wheelTarget = picked.Target;
                wheelSeatCursor = 0;
                wheelFixedSeatMask = picked.FixedSeatMask;
                wheelFixedMember = picked.FixedMember;
                wheelPinnedProfile501 = wheelFixedMember?.ProfileId;
                wheelPointer = Vector2.zero;
                return;
            }
            var target = wheelTarget.Value;
            if (!TryResolveWheelSelection501(target, out var singleMember, out int seatOverride))
            {
                CloseCommandWheel();
                NotificationManagerClass_Notify(ExiliumLanguage.Choice("所选队员已不可用，指令已取消", "Unit unavailable. Order canceled."));
                return;
            }
            var actions = BuildCurrentWheelActions(target, singleMember);
            int actionChoice = WheelSelection(actions.Count);
            CloseCommandWheel();
            if (actionChoice >= 0 && actionChoice < actions.Count)
            {
                DispatchWheelAction(player, target, actions[actionChoice].Kind, actions[actionChoice].Label, overrideSeatMask: seatOverride);
            }
        }

        private static void CaptureWheelLook(PlayerOwner __instance, ref Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> __0)
        {
            var manager = activeInstance;
            if (manager == null || !manager.wheelOpen || manager.currentWorld == null ||
                !Gfl2Ref.Same(__instance.Player, manager.currentWorld.MainPlayer) || __0 == null || __0.Length <= (int)EAxis.LookY) return;
            // Leave movement and lean available, and keep the original crosshair point for positional orders.
            __0[(int)EAxis.TurnX] = __0[(int)EAxis.TurnY] = 0f;
            __0[(int)EAxis.LookX] = __0[(int)EAxis.LookY] = 0f;
        }

        private bool TickCommandWheel(Player player)
        {
            if (wheelHoldActive && !wheelOpen)
            {
                if (!CanOpenCommandWheel(player) || wheelHoldOwner == null)
                {
                    wheelHoldActive = false;
                    wheelHoldOwner = null;
                    return false;
                }
                if (Time.unscaledTime >= wheelHoldTriggerAt)
                {
                    wheelHoldActive = false;
                    try { wheelHoldOwner._quickMumbleAvailable = false; } catch { }
                    wheelOpen = true;
                    wheelTarget = null;
                    wheelSeatCursor = 0;
                    wheelFixedSeatMask = 0;
                    wheelFixedMember = null;
                    wheelPinnedProfile501 = null;
                    wheelPointer = Vector2.zero;
                }
                else
                {
                    return false;
                }
            }
            if (!wheelOpen) return false;
            if (!CanOpenCommandWheel(player))
            {
                CloseCommandWheel();
                return false;
            }
            wheelPointer = Vector2.ClampMagnitude(wheelPointer +
                new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 0.18f, 1f);
            return true;
        }

        private void DrawCommandWheel()
        {
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.53f);
            bool submenu = wheelTarget.HasValue;
            List<WheelLevel1Option> level1 = submenu ? null : BuildLevel1Options();
            List<EchelonWheelAction> actions = null;
            string title = ExiliumLanguage.Choice("选择指挥对象", "Select Unit");
            if (submenu)
            {
                var roleTarget = wheelTarget.Value;
                if (!TryResolveWheelSelection501(roleTarget, out var singleMember, out _))
                {
                    bool canCycle = wheelFixedSeatMask == 0 && EchelonRuntime.SelectSeats(roleTarget) != 0;
                    GUI.Label(new Rect(center.x - 160f, center.y - 25f, 320f, 24f),
                        canCycle ? ExiliumLanguage.Choice("队员不可用，滚轮切换", "Unit unavailable. Scroll to switch.")
                                 : ExiliumLanguage.Choice("队员不可用，右键重选", "Unit unavailable. RMB to reselect."), hudTextStyle);
                    return;
                }
                if (singleMember != null)
                {
                    title = ExiliumLanguage.Choice("单控 · ", "Solo · ") + WheelMemberLabel501(singleMember);
                }
                else
                {
                    int countInRole = CollectWheelRoleCandidates(roleTarget).Count;
                    title = EchelonWheelText.Label(TargetNames[(int)roleTarget]);
                    if (countInRole >= 2)
                        title += ExiliumLanguage.Active ? $" ({countInRole}) · Scroll for solo" : $"（全员 {countInRole} 人 · 滚轮切单人）";
                }
                actions = BuildCurrentWheelActions(roleTarget, singleMember);
            }
            int count = submenu ? actions.Count : level1.Count;
            int selected = WheelSelection(count);
            GUI.Label(new Rect(center.x - 160f, center.y - 25f, 320f, 24f), title, hudTextStyle);
            string hint = !submenu
                ? (selected < 0 ? ExiliumLanguage.Choice("松开 / 右键 取消", "Release or RMB to cancel") : ExiliumLanguage.Choice("左键 进入指令 · 右键 取消", "LMB orders · RMB cancel"))
                : (selected < 0 ? ExiliumLanguage.Choice("右键 返回 · 松开 取消", "RMB back · Release to cancel") : ExiliumLanguage.Choice("松开 / 左键 确认 · 右键 返回", "Release or LMB to issue · RMB back"));
            GUI.Label(new Rect(center.x - 150f, center.y + 2f, 300f, 24f), hint, hudTextStyle);
            float rx = count >= 13 ? 302f : count >= 11 ? 278f : count >= 9 ? 250f : 220f;
            float halfWidth = ExiliumLanguage.Active ? 79f : 68f;
            float ry = count >= 13 ? 198f : count >= 11 ? 182f : count >= 9 ? 162f : 135f;
            if (ExiliumLanguage.Active && count >= 11)
            {
                // The top button and its neighbours need a full label width between centres.
                float step = Mathf.Sin(2f * Mathf.PI / count);
                float margin = Mathf.Max(0f, Screen.width * 0.5f - 4f);
                halfWidth = Mathf.Min(halfWidth, Mathf.Max(0f, (margin * step - 4f) / (2f + step)));
                rx = Mathf.Min(margin - halfWidth, (2f * halfWidth + 4f) / step);
            }
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2f * Mathf.PI / count;
                var box = new Rect(center.x + rx * Mathf.Sin(angle) - halfWidth,
                    center.y - ry * Mathf.Cos(angle) - 15f, 2f * halfWidth, 30f);
                GUI.Box(box, GUIContent.none, hudBoxStyle);
                string label = EchelonWheelText.Label(!submenu ? level1[i].Label : actions[i].Label);
                GUI.Label(box, selected == i ? "<color=#FACC15>▶ " + label + "</color>" : label, hudTextStyle);
            }
            GUI.Label(new Rect(center.x + wheelPointer.x * 160f - 10f, center.y - wheelPointer.y * 95f - 10f, 20f, 20f),
                "<color=#FACC15>•</color>", hudTextStyle);
        }

        /// <summary>
        /// Unified Commander gesture + tactical voice + serialized Doll reply dispatcher for all wheel orders.
        /// Silent orders (HoldFire or movement while the affected sub-squad is in HoldFire) play ONLY first-person
        /// tactical hand gestures with zero voice emission to preserve stealth.
        /// </summary>
        internal void EmitCommanderOrderFeedback(
            Player mainPlayer,
            EInteraction gesture,
            string orderKey,
            EPhraseTrigger cmdrTrigger,
            bool isMajorOrder,
            string wingmanCategory,
            int targetSeatMask,
            bool silent = false,
            EchelonMemberState singleResponder = null,
            EchelonMemberState fallbackResponder = null)
        {
            if (mainPlayer == null) return;
            if (gesture != EInteraction.None)
            {
                // Player routes through MovementContext and the first-person gesture
                // observer. Driving the item animator alone can leave the left hand
                // raised. A busy hand should suppress only the visual acknowledgement.
                try
                {
                    var hands = mainPlayer.HandsController;
                    var movement = mainPlayer.MovementContext;
                    if (hands != null && movement != null && hands.FirearmsAnimator != null &&
                        !hands.IsAiming && !hands.IsAimingButtonPressing && !hands.IsInInteraction() &&
                        movement.PlayerAnimator?.AnimatedInteractions?.IsInteractionPlaying == false)
                        mainPlayer.ShowGesture(gesture);
                }
                catch { }
            }
            if (silent)
            {
                SquadInteractiveDirector.Instance?.CancelSpokenReplies();
                return;
            }

            if (voiceAlertsEnemiesConfig != null && voiceAlertsEnemiesConfig.Value &&
                cmdrTrigger != EPhraseTrigger.None && cmdrTrigger != EPhraseTrigger.PhraseNone &&
                Singleton<GlobalEventDispatcher>.Instantiated)
            {
                try { Singleton<GlobalEventDispatcher>.Instance.SayPhrase(mainPlayer, cmdrTrigger); } catch { }
            }

            if (orderKey == "QuickAck" && (cmdrTrigger == EPhraseTrigger.HoldFire ||
                cmdrTrigger == EPhraseTrigger.NeedWeapon || cmdrTrigger == EPhraseTrigger.OnGrenade))
                cmdrTrigger = EPhraseTrigger.None;
            if (SquadInteractiveDirector.Instance != null)
            {
                if (singleResponder != null)
                {
                    SquadInteractiveDirector.Instance.HandleSingleDollOrder(
                        mainPlayer, singleResponder, orderKey, cmdrTrigger);
                }
                else
                {
                    SquadInteractiveDirector.Instance.HandleCommanderHotkeyOrder(
                        mainPlayer, orderKey, cmdrTrigger, isMajorOrder, wingmanCategory, targetSeatMask);
                }
            }
            else
            {
                var ack = singleResponder ?? fallbackResponder;
                if (ack != null)
                    Banter.PlayDollAcknowledge(ack, EPhraseTrigger.Roger);
            }
        }

        private bool RequestMedic(Player player, bool fromVoicePhrase = false, int overrideSeatMask = 0)
        {
            var nearest = DemoFieldCare.Request(player, overrideSeatMask, Time.time);
            if (nearest == null)
            {
                if (!fromVoicePhrase)
                    NotificationManagerClass_Notify(ExiliumLanguage.Choice("当前没有可响应的医疗队员", "No medics available."));
                return false;
            }
            NotificationManagerClass_Notify(ExiliumLanguage.Display(nearest.Nickname) + ExiliumLanguage.Choice(" · 前往急救", " · Moving to assist"));
            if (fromVoicePhrase) spokenOrderSeats = 1 << (nearest.Seat - 1);
            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(
                    player,
                    EInteraction.ComeWithMeGesture,
                    "Cmd_NeedSupply",
                    EPhraseTrigger.NeedMedkit,
                    isMajorOrder: true,
                    wingmanCategory: "Cover",
                    targetSeatMask: 1 << (nearest.Seat - 1),
                    silent: nearest.HoldFire,
                    singleResponder: nearest);
            }
            return true;
        }

        private void DispatchWheelAction(
            Player player,
            EchelonTarget target,
            EchelonWheelActionKind kind,
            string actionLabel = null,
            bool fromVoicePhrase = false,
            int overrideSeatMask = 0)
        {
            string squadTargetLabel = TargetNames[(int)target];
            if (overrideSeatMask != 0)
            {
                EchelonMemberState only = null;
                int singleCount = 0;
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    if (!m.IsAlive || m.IsDowned) continue;
                    if ((overrideSeatMask & (1 << (m.Seat - 1))) != 0)
                    {
                        only = m;
                        singleCount++;
                    }
                }
                if (singleCount == 1 && only != null)
                    squadTargetLabel = WheelMemberLabel501(only);
            }
            switch (kind)
            {
                case EchelonWheelActionKind.Regroup:
                    IssueSquadOrder(player, EchelonOrder.RegroupUrgent, EchelonWheelText.Label(squadTargetLabel) + " · " + EchelonWheelText.Label(actionLabel ?? "跟随 / 集结"), fromVoicePhrase: fromVoicePhrase, target: target, overrideSeatMask: overrideSeatMask);
                    return;
                case EchelonWheelActionKind.HoldPosition:
                    IssueSquadOrder(player, EchelonOrder.HoldPosition, EchelonWheelText.Label(squadTargetLabel) + " · " + EchelonWheelText.Label(actionLabel ?? "原地驻守"), fromVoicePhrase: fromVoicePhrase, target: target, overrideSeatMask: overrideSeatMask);
                    return;
                case EchelonWheelActionKind.MoveToPoint:
                    IssueSquadOrder(player, EchelonOrder.MoveToPoint, EchelonWheelText.Label(squadTargetLabel) + " · " + EchelonWheelText.Label(actionLabel ?? "定点驻守"), fromVoicePhrase: fromVoicePhrase, target: target, overrideSeatMask: overrideSeatMask);
                    return;
                case EchelonWheelActionKind.PushAssault:
                    IssueSquadOrder(player, EchelonOrder.PushAssault, EchelonWheelText.Label(squadTargetLabel) + " · " + EchelonWheelText.Label(actionLabel ?? "突击"), fromVoicePhrase: fromVoicePhrase, target: target, overrideSeatMask: overrideSeatMask);
                    return;
                case EchelonWheelActionKind.FocusOrSuppress:
                    IssueFocusFireOrSuppressOrder(player, target, overrideSeatMask, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.SniperPriorityZone:
                    IssueSniperPriorityZoneOrder(player, target, overrideSeatMask, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.BreachOrGrenade:
                    IssueBreachOrGrenadeOrder(player, target, overrideSeatMask, forceSmoke: false, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.SmokeCover:
                    IssueBreachOrGrenadeOrder(player, target, overrideSeatMask, forceSmoke: true, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.RequestMedic:
                    RequestMedic(player, fromVoicePhrase, overrideSeatMask);
                    return;
                case EchelonWheelActionKind.SweepAroundPlayer:
                    BeginAreaSweep(player, target, EchelonSweepMode.AroundPlayer, overrideSeatMask, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.SweepAtPoint:
                    BeginAreaSweep(player, target, EchelonSweepMode.AtPoint, overrideSeatMask, fromVoicePhrase: fromVoicePhrase);
                    return;
                case EchelonWheelActionKind.RequestSupply:
                    RequestSupplyDelivery(player, EchelonSupplyCategory.Auto, overrideSeatMask, fromVoicePhrase: fromVoicePhrase, target: target);
                    return;
            }

            int mask = EchelonRuntime.SelectSeats(target);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;
            int applied = 0;
            int appliedMask = 0;
            bool allHoldFire = true;
            EchelonMemberState firstResponder = null;
            bool isOverwatch = kind == EchelonWheelActionKind.SniperOverwatch;
            bool isGuardSniper = kind == EchelonWheelActionKind.GuardSniper;
            Vector3 point = Vector3.zero;
            if (isOverwatch && !TryOrderPoint(player, kind, out point, out _)) return;
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int seatBit = 1 << (m.Seat - 1);
                if ((mask & seatBit) == 0) continue;
                if (isOverwatch || isGuardSniper)
                {
                    if (isOverwatch)
                    {
                        if (EchelonRuntime.ResolveRole != null && EchelonRuntime.RoleOf(m) != EchelonRole.Sniper) continue;
                        m.Lock = EchelonLock.SniperOverwatch;
                        m.OverwatchSweepAligned = false;
                        Vector3 rawPost = EchelonRuntime.FindReachableTacticalNavPoint(point, player.LookDirection,
                            m.Seat % 2 == 0 ? 80f : -80f, 0.45f * m.Seat, 2f);
                        m.TacticalWaypoint = EchelonRuntime.FindHoldCover(m.BotOwner, rawPost);
                    }
                    else
                    {
                        EchelonMemberState nearest = null;
                        float best = float.MaxValue;
                        foreach (var s in EchelonRuntime.ActiveMembers)
                        {
                            if (s.Lock != EchelonLock.SniperOverwatch || !s.IsAlive || s.IsDowned) continue;
                            float dist = (m.Player.Position - s.Player.Position).sqrMagnitude;
                            if (dist < best) { nearest = s; best = dist; }
                        }
                        if (nearest == null) continue;
                        m.GuardAnchor = nearest;
                        m.Lock = EchelonLock.GuardSniper;
                        m.TacticalWaypoint = nearest.TacticalWaypoint.sqrMagnitude > 0.01f
                            ? nearest.TacticalWaypoint
                            : nearest.Player.Position;
                    }
                    m.Order = EchelonOrder.MoveToPoint;
                    if (isOverwatch)
                    {
                        // Directionless 360-degree Sniper Overwatch (Item 3): no uncontrollable fixed watch arrow!
                        m.AnchorWatchDirection = Vector3.zero;
                        m.SavedOverwatchWatchDirection = Vector3.zero;
                    }
                    else
                    {
                        m.AnchorWatchDirection = player.LookDirection;
                        m.SavedOverwatchWatchDirection = player.LookDirection;
                    }
                    m.WaypointAnchorReached = false;
                    m.UrgentRegroupUntil = 0f;
                    m.AssaultObjectiveUntil = 0f;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: m.HoldFire);
                    if (m.HoldFire)
                    {
                        try { m.Player.HandsController?.ShowGesture(EInteraction.OkGesture); } catch { }
                    }
                    else
                    {
                        allHoldFire = false;
                    }
                }
                else
                {
                    // D2 (Conflict 5): Pure ROE switches (HoldFire / ReturnFire / WeaponsFree) NEVER break Lock or
                    // disband SniperOverwatch / GuardSniper positions — even under EchelonTarget.Everyone!
                    m.HoldFire = kind == EchelonWheelActionKind.HoldFire;
                    m.ReturnFire = kind == EchelonWheelActionKind.ReturnFire;
                    if (!m.HoldFire) allHoldFire = false;
                    if (m.HoldFire)
                    {
                        if (m.TacticalAction == EchelonTacticalActionType.BreachAndClear ||
                            (m.TacticalAction == EchelonTacticalActionType.ThrowGrenade &&
                             m.TacticalGrenadeType != EFT.InventoryLogic.ThrowWeapType.smoke_grenade) ||
                            m.CombatOrder != EchelonCombatOrderType.None)
                        {
                            EchelonRuntime.ClearTacticalAndCombatOrders(m);
                        }
                        try
                        {
                            m.BotOwner?.ShootData?.EndShoot();
                            if (m.BotOwner?.Memory != null) m.BotOwner.Memory.GoalEnemy = null;
                        }
                        catch { }
                        EchelonRuntime.EnsureEchelonMovementAuthority(
                            m.BotOwner, forceResync: true, resetSainDecisions: true, clearSainEnemy: true, dropSainAds: true);
                        EchelonRuntime.NotifyStealthEntered(m.BotOwner);
                        try { m.Player.HandsController?.ShowGesture(EInteraction.OkGesture); } catch { }
                    }
                    else if (m.ReturnFire && EchelonRuntime.ShouldEnforceHoldFireLayer(m))
                    {
                        try { m.BotOwner?.ShootData?.EndShoot(); } catch { }
                        EchelonRuntime.EnsureEchelonMovementAuthority(
                            m.BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
                    }
                    if (EchelonRuntime.ShouldSuppressBotFire(m)) m.BotOwner?.ShootData?.EndShoot();
                }
                applied++;
                appliedMask |= seatBit;
                if (firstResponder == null) firstResponder = m;
            }
            string actionText = !string.IsNullOrEmpty(actionLabel) ? actionLabel :
                isOverwatch ? "定点架枪" :
                isGuardSniper ? "护卫架枪队员" :
                kind == EchelonWheelActionKind.HoldFire ? "停火" :
                kind == EchelonWheelActionKind.ReturnFire ? "受击还击" : "自由开火";
            string targetLabel = (overrideSeatMask != 0 && applied == 1 && firstResponder != null)
                ? WheelMemberLabel501(firstResponder)
                : TargetNames[(int)target];
            NotificationManagerClass_Notify(applied == 0 ? ExiliumLanguage.Choice("当前没有符合条件的队员或架枪目标", "No eligible units or overwatch targets.") :
                ExiliumLanguage.Active ? $"{EchelonWheelText.Label(targetLabel)} · {EchelonWheelText.Label(actionText)} ({applied})" :
                targetLabel + " · " + actionText + "（" + applied + " 人）");

            if (applied > 0 && isOverwatch)
            {
                string owBeaconLabel = ExiliumLanguage.Choice(EchelonRuntime.ResolveRole == null ? "🎯 定点架枪 (360°)" : "🎯 狙击架枪点 (360°)", "Overwatch (360°)");
                EchelonRuntime.SetOrderBeacon(appliedMask,
                    "Overwatch",
                    point,
                    owBeaconLabel,
                    new Color(0.68f, 0.56f, 1.0f, 0.96f),
                    9.0f);
            }

            if (fromVoicePhrase) spokenOrderSeats = appliedMask;
            if (applied == 0 || fromVoicePhrase) return;
            if (kind == EchelonWheelActionKind.HoldFire)
            {
                EmitCommanderOrderFeedback(player, EInteraction.HoldGesture, "Order_FollowHoldFire",
                    EPhraseTrigger.HoldFire, false, "Stealth", appliedMask, silent: true, fallbackResponder: firstResponder);
            }
            else if (kind == EchelonWheelActionKind.ReturnFire)
            {
                EmitCommanderOrderFeedback(player, EInteraction.HoldGesture, "QuickAck",
                    EPhraseTrigger.HoldFire, false, "Stealth", appliedMask, silent: false, fallbackResponder: firstResponder);
            }
            else if (kind == EchelonWheelActionKind.WeaponsFree)
            {
                EmitCommanderOrderFeedback(player, EInteraction.ThereGesture, "Order_FollowFire",
                    EPhraseTrigger.Fire, false, "Assault", appliedMask, silent: false, fallbackResponder: firstResponder);
            }
            else if (isOverwatch)
            {
                EmitCommanderOrderFeedback(player, EInteraction.ThereGesture, "Order_MoveToPoint",
                    EPhraseTrigger.HoldPosition, false, "Defense", appliedMask, silent: allHoldFire, fallbackResponder: firstResponder);
            }
            else if (isGuardSniper)
            {
                EmitCommanderOrderFeedback(player, EInteraction.FriendlyGesture, "Cmd_CoverMe",
                    EPhraseTrigger.CoverMe, false, "Cover", appliedMask, silent: allHoldFire, fallbackResponder: firstResponder);
            }
        }

        internal static bool TryGetWheelPreview(out EchelonWheelPreviewSnapshot snap)
        {
            snap = default;
            var manager = activeInstance;
            if (manager == null || !manager.wheelOpen)
                return false;

            snap.WheelOpen = true;
            if (manager.wheelTarget.HasValue)
            {
                snap.InSubmenu = true;
                snap.Target = manager.wheelTarget.Value;
                if (!manager.TryResolveWheelSelection501(snap.Target, out var singleMember, out _))
                    return true; // Keep the wheel open for RMB, without previewing a different unit.
                var actions = manager.BuildCurrentWheelActions(snap.Target, singleMember);
                int choice = manager.WheelSelection(actions.Count);
                if (choice >= 0 && choice < actions.Count)
                {
                    snap.HasHoveredAction = true;
                    snap.HoveredAction = actions[choice].Kind;
                    snap.HoveredLabel = actions[choice].Label;
                }
            }
            return true;
        }

        internal static void ResolveTacticalAimPreview(Player player, EchelonWheelActionKind? action,
            out EchelonAimPreview preview)
        {
            preview = default;
            if (player == null) return;
            Ray ray = EchelonTacticalSight.AimRay(player);
            bool priority = action == EchelonWheelActionKind.SniperPriorityZone;
            if (!action.HasValue || priority || action == EchelonWheelActionKind.FocusOrSuppress)
                preview.AimedEnemy = FindCrosshairHostile(player, ray,
                    priority ? EchelonTacticalSight.PriorityRange : EchelonTacticalSight.FocusRange, out preview.EnemyLockPoint);
            if (preview.AimedEnemy != null)
                preview.ResolvedPoint = preview.AimedEnemy.Position;
            else if ((!action.HasValue || action == EchelonWheelActionKind.BreachOrGrenade) &&
                     (preview.AimedDoor = EchelonTacticalSight.FindDoor(ray)) != null)
                preview.ResolvedPoint = preview.AimedDoor.transform.position;
            else if (action == EchelonWheelActionKind.SweepAroundPlayer || action == EchelonWheelActionKind.HoldPosition)
                preview.ResolvedPoint = player.Position;
            else
            {
                if (action.HasValue && !RequiresPoint(action.Value)) return;
                var resolvedKind = action ?? EchelonWheelActionKind.MoveToPoint;
                ResolveGround(ray, player.Position, resolvedKind, out preview);
                return;
            }
            preview.DistanceMeters = Vector3.Distance(player.Position, preview.ResolvedPoint);
            preview.Valid = true;
        }

        private static bool RequiresPoint(EchelonWheelActionKind kind) =>
            kind == EchelonWheelActionKind.MoveToPoint || kind == EchelonWheelActionKind.PushAssault ||
            kind == EchelonWheelActionKind.SweepAtPoint || kind == EchelonWheelActionKind.SniperOverwatch ||
            kind == EchelonWheelActionKind.SniperPriorityZone || kind == EchelonWheelActionKind.FocusOrSuppress ||
            kind == EchelonWheelActionKind.BreachOrGrenade || kind == EchelonWheelActionKind.SmokeCover;


        private static bool TryOrderPoint(Player player, EchelonWheelActionKind kind, out Vector3 point, out float distance)
        {
            var ray = EchelonTacticalSight.AimRay(player);
            ResolveGround(ray, player.Position, kind, out var preview);
            point = preview.ResolvedPoint;
            distance = preview.DistanceMeters;
            if (!preview.Valid)
            {
                NotificationManagerClass_Notify(preview.Failure);
            }
            return preview.Valid;
        }

        private static void ResolveGround(Ray ray, Vector3 playerPosition, EchelonWheelActionKind kind,
            out EchelonAimPreview preview)
        {
            preview = default;
            float limit = EchelonTacticalSight.PointRange(kind);
            if (!EchelonTacticalSight.TrySurface(ray, limit + Vector3.Distance(playerPosition, ray.origin), out var hit) ||
                (hit.point - playerPosition).sqrMagnitude > limit * limit)
            {
                preview.FailReason = EchelonAimFailReason.MissOrRange;
                preview.Failure = (ExiliumLanguage.Active ? $"No target within {limit:F0} m. Aim again." : $"未命中或超出 {limit:F0} 米范围，请重新指点");
                return;
            }
            preview.HasRawHit = true;
            preview.RawHitPoint = hit.point;
            preview.Failure = ExiliumLanguage.Choice("落点被遮挡或没有可用地面，请重新指点", "Blocked or invalid ground. Aim again.");
            var point = hit.point;
            bool wall = hit.normal.y < 0.45f;
            if (wall)
            {
                // Only project onto the near side. Never drop a ceiling hit onto another floor.
                if (hit.normal.y < -0.45f) { preview.FailReason = EchelonAimFailReason.Ceiling; return; }
                var outward = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                var edge = hit.point + outward * .025f;
                float retreat = .625f;
                if (Physics.Raycast(edge, outward, out var obstacle, retreat, EchelonTacticalSight.SolidMask,
                    QueryTriggerInteraction.Ignore))
                    retreat = obstacle.distance - .10f;
                if (retreat < .10f) { preview.FailReason = EchelonAimFailReason.WallRetreat; return; }
                var backed = edge + outward * retreat;
                if (Physics.CheckSphere(backed, .04f, EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore))
                {
                    preview.FailReason = EchelonAimFailReason.WallSphere;
                    return;
                }
                if (!Physics.Raycast(backed, Vector3.down, out var floor, 5.5f, EchelonTacticalSight.SolidMask,
                        QueryTriggerInteraction.Ignore))
                {
                    preview.FailReason = EchelonAimFailReason.FloorMiss;
                    return;
                }
                if (floor.normal.y < 0.45f) { preview.FailReason = EchelonAimFailReason.FloorNormal; return; }
                point = floor.point;
            }

            bool needNav = kind == EchelonWheelActionKind.MoveToPoint || kind == EchelonWheelActionKind.PushAssault ||
                kind == EchelonWheelActionKind.SweepAtPoint || kind == EchelonWheelActionKind.SniperOverwatch;
            if (needNav)
            {
                bool hasNav = NavMesh.SamplePosition(point, out var nav, 2f, NavMesh.AllAreas);
                // EFT 1.3.5.1 reworked outdoor roads can have small 2m-4.5m unbaked NavMesh holes;
                // on open ground (!wall), allow a wider same-floor snap while keeping Linecast + Clear strict.
                if (!hasNav && !wall)
                    hasNav = NavMesh.SamplePosition(point, out nav, 4.5f, NavMesh.AllAreas);
                if (!hasNav)
                {
                    preview.FailReason = EchelonAimFailReason.NavSample;
                    preview.Failure = ExiliumLanguage.Choice("该处附近无可用导航地面，请指向邻近路面", "No path nearby. Aim at accessible ground.");
                    return;
                }
                if (Mathf.Abs(nav.position.y - point.y) > 1.1f)
                {
                    preview.FailReason = EchelonAimFailReason.NavHeight;
                    return;
                }
                // Lift both endpoints above the higher surface so sloped/buried NavMesh voxels
                // (up to 1.1m below visual terrain) do not self-intersect the terrain collider.
                if ((point - nav.position).sqrMagnitude > 0.0016f)
                {
                    float liftY = Mathf.Max(point.y, nav.position.y) + 0.45f;
                    var a = new Vector3(point.x, liftY, point.z);
                    var b = new Vector3(nav.position.x, liftY, nav.position.z);
                    if (Physics.Linecast(a, b, EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore))
                    {
                        preview.FailReason = EchelonAimFailReason.NavLine;
                        return;
                    }
                }
                point = nav.position;
            }
            // A visible wall through a window is a valid aim even if its base is
            // hidden by the sill. The retreat and vertical drop were checked above.
            if (!wall && needNav)
            {
                var sightCheck = new Vector3(point.x, Mathf.Max(point.y, hit.point.y) + 0.4f, point.z);
                bool clearToNav = EchelonTacticalSight.Clear(ray.origin, sightCheck);
                // When NavMesh snaps slightly sideways (<=0.75m, Linecast already verified clear)
                // behind a tree edge / LOD0Collider, accept if the directly aimed ground point is clear.
                if (!clearToNav &&
                    ((point - hit.point).sqrMagnitude > 0.75f * 0.75f ||
                     !EchelonTacticalSight.Clear(ray.origin, hit.point + Vector3.up * 0.4f)))
                {
                    preview.FailReason = EchelonAimFailReason.AimClear;
                    return;
                }
            }
            float distance = Vector3.Distance(playerPosition, point);
            if (distance > limit)
            {
                preview.FailReason = EchelonAimFailReason.PostNavRange;
                preview.Failure = (ExiliumLanguage.Active ? $"Beyond {limit:F0} m. Aim closer." : $"落点超出 {limit:F0} 米范围，请重新指点");
                return;
            }
            preview.ResolvedPoint = point;
            preview.DistanceMeters = distance;
            preview.SnappedFromWall = (point - hit.point).sqrMagnitude > .72f * .72f;
            preview.FailReason = EchelonAimFailReason.None;
            preview.Failure = null;
            preview.Valid = true;
        }
    }
}
