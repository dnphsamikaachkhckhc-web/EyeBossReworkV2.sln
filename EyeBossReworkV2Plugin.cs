using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;

namespace EyePatternPlugin
{
    [ApiVersion(2, 1)]
    public class EyeCloneLaserPlugin : TerrariaPlugin
    {
        private class CloneUnit
        {
            public int NpcIndex;
            public Vector2 OffsetFromTarget;
            public float LockedAngle;
            public int LaserProjId = -1;
        }

        private class BossSummonState
        {
            public int CooldownTimer;
            public int AttackTimer;
            public bool IsCloneAttackActive;
            public Vector2 LockedCenter;
            public readonly List<CloneUnit> Clones = new List<CloneUnit>();
        }

        private readonly Dictionary<int, BossSummonState> _bossStates = new Dictionary<int, BossSummonState>();
        private readonly HashSet<int> _managedCloneIds = new HashSet<int>();

        public override string Name => "EyeCloneLaserPlugin";
        public override string Version => "1.0.1";
        public override string Author => "Shokuya";
        public override string Description => "เสกร่างโคลน Eye of Cthulhu ล้อมผู้เล่นและยิงลำแสงแบบ Sans";

        public EyeCloneLaserPlugin(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
            }
            base.Dispose(disposing);
        }

        private void OnGameUpdate(EventArgs args)
        {
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];

                if (_managedCloneIds.Contains(i))
                    continue;

                if (!npc.active || npc.type != NPCID.EyeofCthulhu)
                {
                    if (_bossStates.TryGetValue(i, out var deadState))
                    {
                        CleanupClones(deadState);
                        _bossStates.Remove(i);
                    }
                    continue;
                }

                if (!_bossStates.TryGetValue(i, out var state))
                {
                    state = new BossSummonState();
                    _bossStates[i] = state;
                }

                Player target = FindNearestPlayer(npc.Center);
                if (target == null)
                {
                    CleanupClones(state);
                    continue;
                }

                if (!state.IsCloneAttackActive)
                {
                    state.CooldownTimer++;
                    if (state.CooldownTimer >= 420) // ทุก 7 วินาที
                    {
                        state.CooldownTimer = 0;
                        StartCloneLaserAttack(state, target);
                    }
                }
                else
                {
                    UpdateCloneLaserAttack(state, target);
                }
            }
        }

        private void StartCloneLaserAttack(BossSummonState state, Player target)
        {
            CleanupClones(state);
            state.IsCloneAttackActive = true;
            state.AttackTimer = 0;
            state.LockedCenter = target.Center;

            TSPlayer.All.SendWarningMessage("[Eye] ร่างโคลนปรากฏตัว! เตรียมหลบลำแสง!");

            Vector2[] offsets = new Vector2[]
            {
                new Vector2(-360f, -260f),
                new Vector2( 360f, -260f),
                new Vector2(-360f,  260f),
                new Vector2( 360f,  260f)
            };

            foreach (Vector2 offset in offsets)
            {
                Vector2 spawnPos = target.Center + offset;
                int cloneIdx = NPC.NewNPC(NPC.GetNoneSource(), (int)spawnPos.X, (int)spawnPos.Y, NPCID.EyeofCthulhu);

                if (cloneIdx >= 0 && cloneIdx < Main.maxNPCs)
                {
                    NPC clone = Main.npc[cloneIdx];
                    clone.aiStyle = -1;
                    clone.dontTakeDamage = true;
                    clone.noTileCollide = true;
                    clone.noGravity = true;
                    clone.alpha = 110;
                    clone.lifeMax = 999999;
                    clone.life = 999999;

                    NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, cloneIdx);

                    _managedCloneIds.Add(cloneIdx);
                    state.Clones.Add(new CloneUnit
                    {
                        NpcIndex = cloneIdx,
                        OffsetFromTarget = offset
                    });
                }
            }
        }

        private void UpdateCloneLaserAttack(BossSummonState state, Player target)
        {
            state.AttackTimer++;

            // ช่วงที่ 1 (0 - 90 ticks): ลอยตามตำแหน่งและเล็งเป้า
            if (state.AttackTimer <= 90)
            {
                if (state.AttackTimer <= 65)
                {
                    state.LockedCenter = target.Center;
                }

                foreach (var unit in state.Clones)
                {
                    if (!IsValidClone(unit.NpcIndex)) continue;
                    NPC clone = Main.npc[unit.NpcIndex];

                    Vector2 desiredPos = state.LockedCenter + unit.OffsetFromTarget;
                    clone.velocity = (desiredPos - clone.Center) * 0.15f;

                    Vector2 dir = state.LockedCenter - clone.Center;
                    unit.LockedAngle = (float)Math.Atan2(dir.Y, dir.X);
                    clone.rotation = unit.LockedAngle - MathHelper.PiOver2;
                    clone.ai[1] = unit.LockedAngle; // ป้อนมุมให้ PhantasmalDeathray อ่านค่าได้ตรง

                    if (state.AttackTimer % 15 == 0)
                    {
                        Vector2 warnVel = new Vector2((float)Math.Cos(unit.LockedAngle), (float)Math.Sin(unit.LockedAngle)) * 18f;
                        SpawnProjectile(clone.Center, warnVel, ProjectileID.SaucerLaser, 0, 0f, 0f);
                    }

                    NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, unit.NpcIndex);
                }
            }
            // จังหวะยิง (Tick ที่ 91)
            else if (state.AttackTimer == 91)
            {
                foreach (var unit in state.Clones)
                {
                    if (!IsValidClone(unit.NpcIndex)) continue;
                    NPC clone = Main.npc[unit.NpcIndex];

                    clone.velocity = Vector2.Zero;
                    clone.rotation = unit.LockedAngle - MathHelper.PiOver2;
                    clone.ai[1] = unit.LockedAngle;
                    NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, unit.NpcIndex);

                    Vector2 laserDir = new Vector2((float)Math.Cos(unit.LockedAngle), (float)Math.Sin(unit.LockedAngle));
                    unit.LaserProjId = SpawnProjectile(
                        clone.Center,
                        laserDir,
                        ProjectileID.PhantasmalDeathray,
                        60,
                        0f,
                        clone.whoAmI
                    );
                }
            }
            // ช่วงที่ 2 (92 - 195 ticks): ยิงลำแสงค้างไว้
            else if (state.AttackTimer <= 195)
            {
                foreach (var unit in state.Clones)
                {
                    if (!IsValidClone(unit.NpcIndex)) continue;
                    NPC clone = Main.npc[unit.NpcIndex];

                    clone.velocity = Vector2.Zero;
                    clone.rotation = unit.LockedAngle - MathHelper.PiOver2;
                    clone.ai[1] = unit.LockedAngle; // คงมุมไว้ตลอดเวลาที่ยิง
                    NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, unit.NpcIndex);
                }
            }
            // จบท่า
            else
            {
                CleanupClones(state);
            }
        }

        private void CleanupClones(BossSummonState state)
        {
            foreach (var unit in state.Clones)
            {
                if (unit.LaserProjId >= 0 && unit.LaserProjId < Main.maxProjectiles && Main.projectile[unit.LaserProjId].active)
                {
                    Main.projectile[unit.LaserProjId].Kill();
                    NetMessage.SendData((int)PacketTypes.ProjectileDestroy, -1, -1, null, unit.LaserProjId);
                }

                if (unit.NpcIndex >= 0 && unit.NpcIndex < Main.maxNPCs)
                {
                    NPC clone = Main.npc[unit.NpcIndex];
                    if (clone.active)
                    {
                        clone.active = false;
                        clone.life = 0;
                        NetMessage.SendData((int)PacketTypes.NpcUpdate, -1, -1, null, unit.NpcIndex);
                    }
                }
                _managedCloneIds.Remove(unit.NpcIndex);
            }

            state.Clones.Clear();
            state.IsCloneAttackActive = false;
            state.AttackTimer = 0;
        }

        private bool IsValidClone(int idx)
        {
            return idx >= 0 && idx < Main.maxNPCs && Main.npc[idx].active;
        }

        private int SpawnProjectile(Vector2 pos, Vector2 velocity, int type, int damage, float ai0, float ai1)
        {
            int projId = Projectile.NewProjectile(
                NPC.GetNoneSource(),
                pos,
                velocity,
                type,
                damage,
                0f,
                Main.myPlayer,
                ai0,
                ai1
            );

            if (projId >= 0 && projId < Main.maxProjectiles)
            {
                Main.projectile[projId].hostile = true;
                Main.projectile[projId].friendly = false;
                NetMessage.SendData((int)PacketTypes.ProjectileNew, -1, -1, null, projId);
            }

            return projId;
        }

        private Player FindNearestPlayer(Vector2 origin)
        {
            Player best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player p = Main.player[i];
                if (p != null && p.active && !p.dead)
                {
                    float d = Vector2.DistanceSquared(origin, p.Center);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = p;
                    }
                }
            }
            return best;
        }
    }
}
