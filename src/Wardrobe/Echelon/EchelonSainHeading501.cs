using System;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Optional second opinion only. No SAIN bot, brain layer, target or action is requested.
    // WorldTick can trail the caller; the native sight and firing checks remain authoritative.
    internal sealed class EchelonSainHeading501
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private readonly IReader reader;

        internal EchelonSainHeading501()
        {
            Type Sain(string name) => EchelonSainCompatibility501.Find("SAIN", name)
                ?? throw new TypeLoadException(name);
            var world = Sain("SAIN.Components.GameWorldComponent");
            var component = Sain("SAIN.Components.PlayerComponentSpace.PlayerComponent");
            var transform = Sain("SAIN.Classes.PlayerTransformClass");
            var data = Sain("SAIN.Models.PlayerData.PlayerWeaponData");
            // Close the generic accessors once. No Invoke, boxing, component cache or
            // reflection arrays along the per-shot path. Never retain an optional player.
            var bound = typeof(Reader<,,>).MakeGenericType(component, transform, data);
            reader = (IReader)Activator.CreateInstance(bound, new object[] { world });
        }

        internal bool TryRead(EchelonMemberState member, Vector3 liveMuzzle, out Vector3 direction)
        {
            direction = default;
            if (Environment.CurrentManagedThreadId != thread || member == null || !Point(liveMuzzle)) return false;
            try
            {
                var owner = member.BotOwner;
                var player = member.Player;
                if (owner == null || player == null || member.IsDowned || owner.BotState != EBotState.Active ||
                    !EchelonRuntime.TryGetMemberByBot(owner, out var current) || !ReferenceEquals(member, current) ||
                    !Gfl2Ref.Same(owner.GetPlayer, player) || !member.IsAlive) return false;

                var hands = Gfl2Cast.As<Player.FirearmController>(player.HandsController);
                if (hands == null) return false;
                var gun = hands.Item;
                if (gun == null || gun.IsGrenadeLauncher || gun.IsUnderBarrelDeviceActive) return false;
                var port = hands.CurrentFireport;
                if (port == null) return false;
                var original = port.Original;
                if (original == null) return false;
                var barrel = original.position;
                // Do not accept a fallback to the weapon root or a stale barrel after a swap.
                if (!Point(barrel) || !((barrel - liveMuzzle).sqrMagnitude <= .15f * .15f) ||
                    !((barrel - player.Position).sqrMagnitude < 9f)) return false;

                if (!reader.TrySnapshot(player, owner, gun, out var muzzle, out var root, out var candidate))
                    return false;
                // SAIN substitutes WeaponRoot and player.LookDirection if the firearm/port
                // was absent. Its adjusted muzzle can otherwise be behind the live barrel.
                if (!Point(muzzle) || !Point(root) || !((muzzle - root).sqrMagnitude > .0001f) ||
                    !((muzzle - liveMuzzle).sqrMagnitude <= .5f * .5f)) return false;
                float length2 = candidate.sqrMagnitude;
                if (!(length2 >= .98f * .98f && length2 <= 1.02f * 1.02f)) return false;
                direction = candidate.normalized;
                return true;
            }
            catch { return false; } // An optional read must never veto a native action.
        }

        private static bool Point(Vector3 p) => p.sqrMagnitude > .0001f && p.sqrMagnitude < float.MaxValue;

        private interface IReader
        {
            bool TrySnapshot(Player player, BotOwner owner, Weapon gun, out Vector3 muzzle, out Vector3 root,
                out Vector3 direction);
        }

        private sealed class Reader<C, T, D> : IReader where C : UnityEngine.Object where T : class where D : class
        {
            private delegate bool Lookup(IPlayer player, out C component);
            private readonly Lookup lookup;
            private readonly Func<C, bool> active;
            private readonly Func<C, Player> actor;
            private readonly Func<C, BotOwner> bot;
            private readonly Func<C, Weapon> weapon;
            private readonly Func<C, Item> item;
            private readonly Func<C, T> transform;
            private readonly Func<T, D> weaponData;
            private readonly Func<D, Vector3> firePort, weaponRoot, pointDirection;

            private static Func<A, B> Read<A, B>(string name)
            {
                var getter = typeof(A).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetGetMethod();
                if (getter == null || getter.ReturnType != typeof(B) || getter.GetParameters().Length != 0)
                    throw new MissingMemberException(typeof(A).FullName, name);
                return (Func<A, B>)getter.CreateDelegate(typeof(Func<A, B>));
            }

            public Reader(Type world)
            {
                var args = new[] { typeof(IPlayer), typeof(C).MakeByRefType() };
                var method = world.GetMethod("TryGetPlayerComponent", BindingFlags.Public | BindingFlags.Static,
                    null, args, null);
                if (method == null || method.ReturnType != typeof(bool) || method.IsGenericMethod)
                    throw new MissingMethodException();
                var signature = method.GetParameters();
                if (signature[0].ParameterType != args[0] || signature[1].ParameterType != args[1] ||
                    !signature[1].IsOut) throw new MissingMethodException();
                lookup = (Lookup)method.CreateDelegate(typeof(Lookup));
                active = Read<C, bool>("IsActive");
                actor = Read<C, Player>("Player");
                bot = Read<C, BotOwner>("BotOwner");
                weapon = Read<C, Weapon>("CurrentWeapon");
                item = Read<C, Item>("ItemInHands");
                transform = Read<C, T>("Transform");
                weaponData = Read<T, D>("WeaponData");
                firePort = Read<D, Vector3>("FirePort");
                weaponRoot = Read<D, Vector3>("WeaponRoot");
                pointDirection = Read<D, Vector3>("PointDirection");
            }

            public bool TrySnapshot(Player player, BotOwner owner, Weapon gun, out Vector3 muzzle, out Vector3 root,
                out Vector3 direction)
            {
                muzzle = root = direction = default;
                // The SAIN lookup is keyed by profile, so independently verify live identities.
                if (!lookup(player, out var c) || c == null || !active(c) || !Gfl2Ref.Same(actor(c), player) ||
                    !Gfl2Ref.Same(bot(c), owner) || !Gfl2Ref.Same(weapon(c), gun) || !Gfl2Ref.Same(item(c), gun))
                    return false;
                var t = transform(c);
                var data = t == null ? null : weaponData(t);
                if (data == null) return false;
                muzzle = firePort(data);
                root = weaponRoot(data);
                direction = pointDirection(data);
                return true;
            }
        }
    }
}
