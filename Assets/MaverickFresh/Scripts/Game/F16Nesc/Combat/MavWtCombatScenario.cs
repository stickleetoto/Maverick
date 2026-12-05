using System.Collections.Generic;
using UnityEngine;

namespace MaverickFresh
{
    /// <summary>Marks an aircraft spawned by <see cref="MavWtCombatScenario"/> (an opponent on the legacy AI stack).</summary>
    [DisallowMultipleComponent]
    public sealed class MavWtEnemyMarker : MonoBehaviour
    {
    }

    /// <summary>
    /// A skirmish for the NESC F-16 in <c>Mav_InGame</c>: after a short delay an enemy F-15 (the existing enemy AI, its own
    /// legacy flight stack on its own Rigidbody - nothing shared with the player's six-DoF body) appears ahead; when it is
    /// shot down another comes after a pause. Each enemy gets a damage state, a combatant entry, a gun and AI weapons.
    /// Counts kills. <see cref="SpawnEnemiesOnStart"/> lets tests keep the sky empty until they want an opponent.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MavWtCombatScenario : MonoBehaviour
    {
        /// <summary>Global switch read when the scenario starts (tests set it false before loading the scene).</summary>
        public static bool SpawnEnemiesOnStart = true;

        public MavWtCombatant player;
        public GameObject enemyVisualSource;
        public bool spawnEnemies = true;
        public int maxEnemies = 1;
        public float firstSpawnDelayS = 8f;
        public float respawnDelayS = 15f;
        public Vector3 firstSpawnOffsetLocal = new Vector3(900f, 150f, 7000f);
        public float respawnRangeM = 8000f;
        public float enemyStartSpeedMps = 230f;

        [Header("State")]
        public int kills;
        public int spawned;
        public readonly List<GameObject> enemies = new List<GameObject>();
        public string status = "waiting";

        private float nextSpawnTime;

        private void Start()
        {
            spawnEnemies &= SpawnEnemiesOnStart;
            nextSpawnTime = Time.time + firstSpawnDelayS;
        }

        private void Update()
        {
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                GameObject e = enemies[i];
                MavAircraftDamageState dmg = e != null ? e.GetComponent<MavAircraftDamageState>() : null;
                if (e == null || (dmg != null && dmg.destroyed))
                {
                    if (dmg != null && dmg.destroyed)
                    {
                        kills++;
                        status = "splash: " + dmg.displayName + " (" + dmg.lastHitSource + ")";
                        Destroy(e, 3f);
                    }
                    enemies.RemoveAt(i);
                    nextSpawnTime = Time.time + respawnDelayS;
                }
            }

            if (spawnEnemies && player != null && player.Alive && enemies.Count < maxEnemies && Time.time >= nextSpawnTime)
            {
                Vector3 offset = spawned == 0 ? firstSpawnOffsetLocal : RandomOffset();
                SpawnEnemy(offset);
            }
        }

        private Vector3 RandomOffset()
        {
            float bearing = Random.Range(-70f, 70f) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(bearing) * respawnRangeM, Random.Range(-300f, 600f), Mathf.Cos(bearing) * respawnRangeM);
        }

        /// <summary>Spawns one enemy at <paramref name="offsetLocal"/> (player-heading frame, m) and arms it.</summary>
        public GameObject SpawnEnemy(Vector3 offsetLocal)
        {
            GameObject host = new GameObject("Mav_WT_EnemySpawner (temporary)");
            MavEnemyF15Spawner spawner = host.AddComponent<MavEnemyF15Spawner>();
            spawner.spawnOnStart = false;
            spawner.spawnOnlyIfMissing = false;
            spawner.enemyName = "Mav_Enemy_F15EX_" + (spawned + 1);
            spawner.f15VisualSource = enemyVisualSource;
            spawner.spawnOffsetLocal = offsetLocal;
            spawner.startSpeed = enemyStartSpeedMps;
            GameObject enemy = spawner.SpawnEnemy();
            Destroy(host);
            if (enemy == null)
            {
                status = "enemy spawn failed: " + spawner.status;
                return null;
            }

            ArmEnemy(enemy, player);
            enemies.Add(enemy);
            spawned++;
            status = "enemy " + spawned + " inbound";
            return enemy;
        }

        /// <summary>Gives an AI aircraft what the combat loop needs: damage state, combatant entry, gun, AI weapons.</summary>
        public static void ArmEnemy(GameObject enemy, MavWtCombatant player)
        {
            enemy.AddComponent<MavWtEnemyMarker>();
            MavAircraftDamageState dmg = enemy.GetComponent<MavAircraftDamageState>();
            if (dmg == null)
                dmg = enemy.AddComponent<MavAircraftDamageState>();
            dmg.displayName = "Enemy F-15";
            dmg.team = 1;
            dmg.maxHealth = 100f;
            dmg.health = 100f;
            dmg.disableOnDestroyed = true;
            dmg.destroyDelay = 2f;

            MavWtCombatant c = enemy.AddComponent<MavWtCombatant>();
            c.team = 1;
            c.displayName = "Enemy F-15";
            c.hitRadiusM = 6.5f;
            c.baseHeat = 1.6f;
            c.body = enemy.GetComponent<Rigidbody>();
            c.damageReceiver = dmg;

            MavWtGun gun = enemy.AddComponent<MavWtGun>();
            gun.owner = c;
            gun.frame = enemy.transform;
            gun.rounds = 940;
            gun.muzzleOffsetLocal = new Vector3(1.2f, 0.5f, 5f);

            MavWtAiWeapons ai = enemy.AddComponent<MavWtAiWeapons>();
            ai.owner = c;
            ai.gun = gun;
            ai.target = player;
        }
    }
}
