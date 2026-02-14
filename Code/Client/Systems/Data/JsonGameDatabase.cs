using UnityEngine;
using Riviana.Domain;

namespace Riviana.Systems
{
    
    [DefaultExecutionOrder(-100)]
    public sealed class JsonGameDatabase : MonoBehaviour
    {
        public static JsonGameDatabase Instance { get; private set; }

        public PlayerConfig   Player   { get; private set; }
        public AbilityDatabase Abilities { get; private set; }
        public EnemyDatabase   Enemies   { get; private set; }

        [Header("Logging")]
        public bool verbose = true;

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            LoadAll();
        }

        public void LoadAll()
        {
            // Player
            var playerTa = Resources.Load<TextAsset>("Configs/Player");
            if (!playerTa)
            {
                Debug.LogError("[DB] Missing Resources/Configs/Player.json");
                Player = new PlayerConfig();
            }
            else
            {
                Player = JsonUtility.FromJson<PlayerConfig>(playerTa.text);
                if (verbose)
                    Debug.Log($"[DB] Player loaded: baseHpPerVit={Player.derived.baseHpPerVit}, STR={Player.@base.str}, VIT={Player.@base.vitality}");
            }

            // Abilities
            var abilitiesTa = Resources.Load<TextAsset>("Configs/Abilities");
            if (!abilitiesTa)
            {
                Debug.LogError("[DB] Missing Resources/Configs/Abilities.json");
                Abilities = new AbilityDatabase { abilities = new AbilityConfig[0] };
            }
            else
            {
                Abilities = JsonUtility.FromJson<AbilityDatabase>(abilitiesTa.text);
                if (verbose)
                    Debug.Log($"[DB] Abilities loaded: {(Abilities.abilities!=null?Abilities.abilities.Length:0)} records");
            }

            // Enemies
            var enemiesTa = Resources.Load<TextAsset>("Configs/Enemies");
            if (!enemiesTa)
            {
                Debug.LogWarning("[DB] Missing Resources/Configs/Enemies.json (ok while prototyping).");
                Enemies = new EnemyDatabase { enemies = new EnemyConfig[0] };
            }
            else
            {
                Enemies = JsonUtility.FromJson<EnemyDatabase>(enemiesTa.text);
                if (verbose)
                    Debug.Log($"[DB] Enemies loaded: {(Enemies.enemies!=null?Enemies.enemies.Length:0)} records");
            }
        }

        // ----- Convenience lookups -----

        public AbilityConfig GetAbility(string id)
        {
            if (Abilities?.abilities == null) return null;
            for (int i = 0; i < Abilities.abilities.Length; i++)
                if (Abilities.abilities[i].id == id) return Abilities.abilities[i];
            return null;
        }

        public AbilityConfig AbilityOrNull(string id) => GetAbility(id);

        public EnemyConfig GetEnemy(string id)
        {
            if (Enemies?.enemies == null) return null;
            for (int i = 0; i < Enemies.enemies.Length; i++)
                if (Enemies.enemies[i].id == id) return Enemies.enemies[i];
            return null;
        }

        public EnemyConfig EnemyOrNull(string id) => GetEnemy(id);
    }
}
