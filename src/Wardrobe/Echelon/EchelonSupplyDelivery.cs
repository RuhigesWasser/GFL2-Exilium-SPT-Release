using System;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public enum EchelonSupplyCategory
    {
        Auto = 0,
        Medical = 1,
        Ammo = 2,
        Grenade = 3,
        Provisions = 4
    }

    internal sealed partial class EchelonRaidManager
    {
        private struct CommanderMedicalNeed
        {
            public bool HeavyBleed;
            public bool LightBleed;
            public bool Fracture;
            public bool BlackedLimb;
            public bool LowHp;
            public bool Pain;
            public float Hydration;
            public float Energy;
        }

        private static CommanderMedicalNeed InspectCommanderMedicalNeed(Player mainPlayer)
        {
            var need = new CommanderMedicalNeed { Hydration = 100f, Energy = 100f };
            var hc = mainPlayer?.ActiveHealthController;
            if (hc == null) return need;
            try
            {
                need.HeavyBleed = hc.FindActiveEffect<IHeavyBleeding>(EBodyPart.Common) != null;
                need.LightBleed = hc.FindActiveEffect<ILightBleeding>(EBodyPart.Common) != null;
                need.Fracture = hc.FindActiveEffect<IFracture>(EBodyPart.Common) != null;
                need.Pain = hc.FindActiveEffect<IPain>(EBodyPart.Common) != null;
                need.Hydration = hc.Hydration.Current;
                need.Energy = hc.Energy.Current;

                EBodyPart[] parts =
                {
                    EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
                    EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg
                };
                float curTotal = 0f, maxTotal = 0f;
                for (int i = 0; i < parts.Length; i++)
                {
                    var p = parts[i];
                    if (!need.HeavyBleed && hc.FindActiveEffect<IHeavyBleeding>(p) != null) need.HeavyBleed = true;
                    if (!need.LightBleed && hc.FindActiveEffect<ILightBleeding>(p) != null) need.LightBleed = true;
                    if (!need.Fracture && hc.FindActiveEffect<IFracture>(p) != null) need.Fracture = true;
                    if (!need.Pain && hc.FindActiveEffect<IPain>(p) != null) need.Pain = true;
                    if (p != EBodyPart.Head && p != EBodyPart.Chest && hc.IsBodyPartDestroyed(p))
                        need.BlackedLimb = true;
                    var bh = hc.GetBodyPartHealth(p, false);
                    curTotal += bh.Current;
                    maxTotal += bh.Maximum;
                }
                if (maxTotal > 1f && (curTotal / maxTotal) < 0.85f)
                    need.LowHp = true;
            }
            catch { }
            return need;
        }

        private static Weapon ResolveCommanderActiveWeapon(Player mainPlayer)
        {
            if (mainPlayer == null) return null;
            if (mainPlayer.HandsController?.Item is Weapon heldWpn)
                return heldWpn;
            var p1 = mainPlayer.Equipment?.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem as Weapon;
            if (p1 != null) return p1;
            return mainPlayer.Equipment?.GetSlot(EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem as Weapon;
        }

        private static int ScoreSupplyItem(
            Item item,
            EchelonSupplyCategory category,
            in CommanderMedicalNeed need,
            Weapon cmdWeapon,
            Slot cmdMagSlot,
            out int dropCount)
        {
            dropCount = 0;
            if (item == null) return 0;

            var hec = item.GetItemComponent<HealthEffectsComponent>();
            var medKit = item.GetItemComponent<MedKitComponent>();

            if (category == EchelonSupplyCategory.Medical)
            {
                if (!(item is Meds || item is MedKit || item is Medical || item is Drugs || item is Stimulator))
                    return 0;
                int score = 10;
                bool CanCure(EDamageEffectType eff)
                {
                    if (hec?.DamageEffects == null || !hec.DamageEffects.TryGetValue(eff, out var spec))
                        return false;
                    if (medKit != null && spec.Cost > 0 && medKit.HpResource < spec.Cost)
                        return false;
                    return true;
                }
                bool curesHeavy = CanCure(EDamageEffectType.HeavyBleeding);
                bool curesLight = CanCure(EDamageEffectType.LightBleeding);
                bool curesFrac = CanCure(EDamageEffectType.Fracture);
                bool curesBlack = CanCure(EDamageEffectType.DestroyedPart);
                bool curesPain = CanCure(EDamageEffectType.Pain);
                bool hasMedHp = medKit != null && medKit.HpResource > 1f;

                if (need.HeavyBleed && curesHeavy) score += 120;
                if (need.LightBleed && curesLight) score += 95;
                if (need.Fracture && curesFrac) score += 85;
                if (need.BlackedLimb && curesBlack) score += 80;
                if (need.LowHp && hasMedHp) score += 75;
                if (need.Pain && curesPain) score += 60;

                // General fallback preferences when no urgent wound is flagged
                if (score == 10)
                {
                    if (hasMedHp) score += 45;
                    else if (curesHeavy || curesLight) score += 30;
                    else if (item is Stimulator || curesPain) score += 25;
                }
                return score;
            }

            if (category == EchelonSupplyCategory.Ammo)
            {
                string wantCaliber = cmdWeapon?.AmmoCaliber ?? "";
                if (item is Magazine mag && mag.Count > 0)
                {
                    if (!string.IsNullOrEmpty(wantCaliber))
                    {
                        var firstAmmo = mag.FirstRealAmmo() as Ammo;
                        if (firstAmmo != null && !string.Equals(firstAmmo.Caliber, wantCaliber, StringComparison.OrdinalIgnoreCase))
                            return 0;
                    }
                    bool fitsMagSlot = false;
                    try
                    {
                        if (cmdMagSlot?.Filters != null)
                        {
                            for (int i = 0; i < cmdMagSlot.Filters.Length; i++)
                            {
                                if (cmdMagSlot.Filters[i].CheckItemFilter(mag))
                                {
                                    fitsMagSlot = true;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }

                    if (fitsMagSlot)
                        return 140 + Math.Min(60, mag.Count);

                    if (string.IsNullOrEmpty(wantCaliber))
                        return 40 + Math.Min(40, mag.Count);
                    return 0;
                }

                if (item is Ammo ammo)
                {
                    bool caliberMatch = !string.IsNullOrEmpty(wantCaliber) &&
                                        string.Equals(ammo.Caliber, wantCaliber, StringComparison.OrdinalIgnoreCase);
                    if (!caliberMatch && !string.IsNullOrEmpty(wantCaliber))
                        return 0;
                    dropCount = Math.Min(Math.Max(1, ammo.StackObjectsCount), 30);
                    return (caliberMatch ? 110 : 30) + Math.Min(60, ammo.PenetrationPower);
                }
                return 0;
            }

            if (category == EchelonSupplyCategory.Grenade)
            {
                if (item is ThrowWeap tw)
                {
                    if (tw.ThrowType == ThrowWeapType.frag_grenade) return 110;
                    if (tw.ThrowType == ThrowWeapType.flash_grenade || tw.ThrowType == ThrowWeapType.stun_grenade) return 90;
                    return 75;
                }
                return 0;
            }

            if (category == EchelonSupplyCategory.Provisions)
            {
                if (item is FoodDrink || item is Food || item is Drink)
                {
                    float hydGain = 0f;
                    float engGain = 0f;
                    if (hec?.HealthEffects != null)
                    {
                        if (hec.HealthEffects.TryGetValue(EHealthFactorType.Hydration, out var hf)) hydGain = hf.Value;
                        if (hec.HealthEffects.TryGetValue(EHealthFactorType.Energy, out var ef)) engGain = ef.Value;
                    }
                    bool preferDrink = need.Hydration <= need.Energy;
                    int score = 50;
                    if (preferDrink && hydGain > 0f) score += 60 + Mathf.RoundToInt(Mathf.Min(40f, hydGain));
                    else if (!preferDrink && engGain > 0f) score += 60 + Mathf.RoundToInt(Mathf.Min(40f, engGain));
                    else if (hydGain > 0f || engGain > 0f) score += 30;
                    return score;
                }
                if (item is Stimulator)
                    return 40;
                return 0;
            }

            return 0;
        }

        private EchelonSupplyCategory ResolveAutoSupplyCategory(Player mainPlayer, in CommanderMedicalNeed need, Weapon cmdWeapon)
        {
            if (need.HeavyBleed || need.LightBleed || need.Fracture || need.BlackedLimb || need.LowHp || need.Pain)
                return EchelonSupplyCategory.Medical;

            if (cmdWeapon != null)
            {
                try
                {
                    var curMag = cmdWeapon.GetCurrentMagazine();
                    if (curMag != null && curMag.MaxCount > 0 && curMag.Count <= curMag.MaxCount * 0.35f)
                        return EchelonSupplyCategory.Ammo;
                }
                catch { }
            }

            if (need.Hydration < 48f || need.Energy < 48f)
                return EchelonSupplyCategory.Provisions;

            return EchelonSupplyCategory.Medical;
        }

        internal bool RequestSupplyDelivery(
            Player mainPlayer,
            EchelonSupplyCategory requestedCategory,
            int overrideSeatMask = 0,
            bool fromVoicePhrase = false,
            EchelonTarget target = EchelonTarget.Squad)
        {
            if (mainPlayer == null || EchelonRuntime.ActiveMembers.Count == 0 || EchelonRuntime.IsCommanderDowned)
                return false;

            int seatMask = overrideSeatMask != 0 ? overrideSeatMask : EchelonRuntime.SelectSeats(target);
            bool skipAnchoredOrBreach = overrideSeatMask == 0 &&
                (target == EchelonTarget.Squad || target == EchelonTarget.Everyone);

            var need = InspectCommanderMedicalNeed(mainPlayer);
            var cmdWeapon = ResolveCommanderActiveWeapon(mainPlayer);
            var cmdMagSlot = cmdWeapon?.GetMagazineSlot();

            EchelonSupplyCategory[] probeOrder;
            if (requestedCategory == EchelonSupplyCategory.Auto)
            {
                var first = ResolveAutoSupplyCategory(mainPlayer, need, cmdWeapon);
                probeOrder = new[]
                {
                    first,
                    EchelonSupplyCategory.Medical,
                    EchelonSupplyCategory.Ammo,
                    EchelonSupplyCategory.Provisions,
                    EchelonSupplyCategory.Grenade
                };
            }
            else
            {
                probeOrder = new[] { requestedCategory };
            }

            EchelonMemberState bestCarrier = null;
            Item bestItem = null;
            EchelonSupplyCategory matchedCat = requestedCategory;
            int bestDropCount = 0;
            float bestCompositeScore = float.NegativeInfinity;

            for (int cIdx = 0; cIdx < probeOrder.Length; cIdx++)
            {
                var cat = probeOrder[cIdx];
                if (cIdx > 0 && cat == probeOrder[0]) continue;

                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask || m.IsBagOpenByCommander || m.Player == null)
                        continue;
                    if ((seatMask & (1 << (m.Seat - 1))) == 0)
                        continue;
                    if (skipAnchoredOrBreach)
                    {
                        if (m.Lock != EchelonLock.None ||
                            m.Order == EchelonOrder.HoldPosition ||
                            m.Order == EchelonOrder.MoveToPoint)
                            continue;
                        if (m.TacticalAction == EchelonTacticalActionType.BreachAndClear && Time.time < m.TacticalActionUntil)
                            continue;
                    }

                    var bp = m.Player.Equipment?.GetSlot(EquipmentSlot.Backpack)?.ContainedItem as CompoundItem;
                    if (bp?.Grids == null) continue;

                    float dist = Vector3.Distance(m.Player.Position, mainPlayer.Position);
                    foreach (var grid in bp.Grids)
                    {
                        if (grid?.Items == null) continue;
                        foreach (var topItem in grid.Items)
                        {
                            int itemScore = ScoreSupplyItem(topItem, cat, need, cmdWeapon, cmdMagSlot, out int dropCnt);
                            if (itemScore <= 0) continue;
                            float composite = itemScore * 10f - dist * 1.4f;
                            if (composite > bestCompositeScore)
                            {
                                bestCompositeScore = composite;
                                bestCarrier = m;
                                bestItem = topItem;
                                matchedCat = cat;
                                bestDropCount = dropCnt;
                            }
                        }
                    }
                }

                if (bestCarrier != null && bestItem != null)
                    break;
            }

            if (bestCarrier == null || bestItem == null)
            {
                string catZh = requestedCategory == EchelonSupplyCategory.Ammo ? "匹配口径弹药/弹匣"
                    : requestedCategory == EchelonSupplyCategory.Grenade ? "战术投掷物"
                    : requestedCategory == EchelonSupplyCategory.Provisions ? "饮食/针剂"
                    : "可用补给物资";
                string catEn = requestedCategory == EchelonSupplyCategory.Ammo ? "matching ammo or magazines"
                    : requestedCategory == EchelonSupplyCategory.Grenade ? "grenades"
                    : requestedCategory == EchelonSupplyCategory.Provisions ? "food, drinks or injectors"
                    : requestedCategory == EchelonSupplyCategory.Medical ? "medical supplies"
                    : "usable supplies";
                NotificationManagerClass_Notify(ExiliumLanguage.Active
                    ? $"No {catEn} in squad packs. Stock them in the preparation room before deployment."
                    : $"小队携行包中暂未找到{catZh}（可在整备室【05 携行包】预先装填）");
                return false;
            }

            EchelonRuntime.ClearTacticalAndCombatOrders(bestCarrier);
            bestCarrier.TacticalAction = EchelonTacticalActionType.DeliverSupply;
            bestCarrier.TacticalActionUntil = Time.time + 20.0f;
            bestCarrier.PendingSupplyItem = bestItem;
            bestCarrier.PendingSupplyCategory = matchedCat;
            bestCarrier.PendingSupplyDropCount = bestDropCount;
            bestCarrier.SupplyDropInFlight = false;

            string itemName = ResolveSupplyDisplayName(bestItem);
            string qtySuffix = bestDropCount > 0 && bestDropCount < bestItem.StackObjectsCount ? $" ×{bestDropCount}" : "";
            NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{EchelonWheelText.Member(bestCarrier)} · Delivering {itemName}{qtySuffix}" : $"{bestCarrier.Nickname} · 正携【{itemName}{qtySuffix}】赶来投送补给！"));

            if (fromVoicePhrase) spokenOrderSeats = 1 << (bestCarrier.Seat - 1);
            if (!fromVoicePhrase)
            {
                EPhraseTrigger trig = matchedCat == EchelonSupplyCategory.Ammo ? EPhraseTrigger.NeedAmmo
                    : matchedCat == EchelonSupplyCategory.Grenade ? EPhraseTrigger.NeedFrag
                    : matchedCat == EchelonSupplyCategory.Provisions ? EPhraseTrigger.NeedWeapon
                    : EPhraseTrigger.NeedMedkit;
                EmitCommanderOrderFeedback(
                    mainPlayer,
                    EInteraction.ComeWithMeGesture,
                    "Cmd_NeedSupply",
                    trig,
                    isMajorOrder: false,
                    wingmanCategory: "Cover",
                    targetSeatMask: 1 << (bestCarrier.Seat - 1),
                    silent: bestCarrier.HoldFire,
                    singleResponder: bestCarrier);
            }
            return true;
        }

        internal static string ResolveSupplyDisplayName(Item item)
        {
            string fallback = ExiliumLanguage.Choice("补给物资", "Supplies");
            if (item == null) return fallback;
            try
            {
                string key = item.TemplateId.ToString() + " ShortName";
                string loc = key.Localized();
                if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, key, StringComparison.OrdinalIgnoreCase))
                    return loc.Trim();
            }
            catch { }
            try
            {
                string name = item.ShortName.Localized();
                if (!string.IsNullOrWhiteSpace(name) && !name.EndsWith(" ShortName", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(name, item.TemplateId.ToString(), StringComparison.OrdinalIgnoreCase))
                    return name.Trim();
            }
            catch { }
            return fallback;
        }
    }

    public static partial class EchelonRuntime
    {
        private static bool IsItemStillInsideDollBackpack(EchelonMemberState m, Item item)
        {
            if (m?.Player == null || item == null) return false;
            var bp = m.Player.Equipment?.GetSlot(EquipmentSlot.Backpack)?.ContainedItem as CompoundItem;
            if (bp?.Grids == null) return false;
            foreach (var g in bp.Grids)
            {
                if (g?.Items == null) continue;
                foreach (var it in g.Items)
                {
                    if (ReferenceEquals(it, item) || string.Equals(it.Id, item.Id, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        internal static void TickDeliverSupply(EchelonMemberState m)
        {
            if (m == null || m.BotOwner == null || m.Player == null || m.Commander == null)
            {
                ClearTacticalActionOnly(m);
                return;
            }

            if (m.SupplyDropInFlight)
            {
                m.BotOwner.Sprint(false, false);
                m.BotOwner.Mover?.Stop();
                m.BotOwner.Steering?.LookToPoint(m.Commander.Position + Vector3.up * 1.25f);
                return;
            }

            var item = m.PendingSupplyItem;
            if (item == null || !IsItemStillInsideDollBackpack(m, item))
            {
                ClearTacticalActionOnly(m);
                return;
            }

            var bot = m.BotOwner;
            float now = Time.time;
            float dist = Vector3.Distance(m.Player.Position, m.Commander.Position);
            if (dist > 2.35f)
            {
                var engage = TickEchelonCombatEngagement(m, isMoving: true);
                bool shooting = WeaponRaised(engage) || (now - m.LastCombatEngageTime) < 0.75f;
                UpdateActiveMoveStuckTracker(m, now);
                if (TryAutoUnstuckIfNeeded(m, m.Commander.Position, now))
                    return;
                if (now >= m.NextMoveCommandTime)
                {
                    m.NextMoveCommandTime = now + 0.40f;
                    bool allowSprint = !m.HoldFire && !shooting && dist > 3.8f;
                    IssueReliableBotMove(bot, m.Commander.Position, true, allowSprint, 1f, 1f);
                }
                return;
            }

            ResetUnstuckTracker(m);
            bot.Sprint(false, false);
            bot.Mover?.Stop();
            bot.Steering?.LookToPoint(m.Commander.Position + Vector3.up * 1.35f);

            var ic = m.Player.InventoryController;
            if (ic == null || ic.Locked)
                return;

            string itemName = EchelonRaidManager.ResolveSupplyDisplayName(item);
            int dropCount = m.PendingSupplyDropCount;
            bool needPartialSplit = dropCount > 0 && dropCount < item.StackObjectsCount;

            try
            {
                if (needPartialSplit)
                {
                    var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                    if (gw == null)
                    {
                        EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + ExiliumLanguage.Choice(" · 弹药投送受阻，请直接按 [F] 打开携行包取用", " · Ammo delivery blocked. Press [F] to open the pack."));
                        ClearTacticalActionOnly(m);
                        return;
                    }
                    var splitRes = ItemManipulator.SplitToNowhere(item, dropCount, ic, ic, simulate: false);
                    if (splitRes.Succeeded && splitRes.Value?.ResultItem != null)
                    {
                        try
                        {
                            gw.ThrowItem(splitRes.Value.ResultItem, m.Player, null);
                            EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + (ExiliumLanguage.Active ? $" · Dropped {itemName} ×{dropCount} at your feet." : $" · 已将【{itemName} ×{dropCount}】投放至您脚边！"));
                            try { m.Player.HandsController?.ShowGesture(EInteraction.FriendlyGesture); } catch { }
                        }
                        catch (Exception throwEx)
                        {
                            try { splitRes.Value.RollBack(); } catch { }
                            Rendering.Plugin.Log?.LogWarning("[GFL2-Supply] Split ThrowItem failed and rolled back: " + throwEx.Message);
                            EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + ExiliumLanguage.Choice(" · 弹药投送受阻，请直接按 [F] 打开携行包取用", " · Ammo delivery blocked. Press [F] to open the pack."));
                        }
                        ClearTacticalActionOnly(m);
                        return;
                    }
                    // Never fall through and drop the entire ammo stack if partial split failed.
                    EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + ExiliumLanguage.Choice(" · 弹药分堆受阻，请直接按 [F] 打开携行包取用", " · Cannot split ammo. Press [F] to open the pack."));
                    ClearTacticalActionOnly(m);
                    return;
                }

                m.SupplyDropInFlight = true;
                int dropSeq = ++m.SupplyDropSeq;
                ic.ThrowItem(item, true, result =>
                {
                    try
                    {
                        if (result.Succeed)
                            EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + (ExiliumLanguage.Active ? $" · Dropped {itemName} at your feet." : $" · 已将【{itemName}】投放至您脚边！"));
                        else
                            EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + ExiliumLanguage.Choice(" · 物资投送受阻，请直接按 [F] 打开携行包取用", " · Delivery blocked. Press [F] to open the pack."));
                    }
                    catch { }
                    if (m.SupplyDropSeq == dropSeq && m.TacticalAction == EchelonTacticalActionType.DeliverSupply)
                        ClearTacticalActionOnly(m);
                });
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Supply] DeliverSupply ThrowItem warning: " + e.Message);
                ClearTacticalActionOnly(m);
            }
        }
    }
}
