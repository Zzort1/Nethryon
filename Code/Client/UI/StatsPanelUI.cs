using UnityEngine;
using TMPro;
using System.Text;
using Unity.Netcode;

namespace Riviana.Client.UI
{
    public sealed class StatsPanelUI : MonoBehaviour
    {
        public PlayerInit playerInit;          // will be auto-wired to the owned player
        public PlayerExperience playerXP;      // "
        public Health playerHealth;            // "
        public TextMeshProUGUI statsLabel;

        GameObject _ownedPlayer;

        void OnEnable()
        {
            WireToOwnedPlayer();

            if (playerInit)
            {
                playerInit.OnSnapshotChanged -= OnSnapshotChanged;  // avoid dupes
                playerInit.OnSnapshotChanged += OnSnapshotChanged;
            }

            if (playerXP)
            {
                playerXP.OnProgressChanged -= OnProgressChanged;
                playerXP.OnProgressChanged += OnProgressChanged;
            }
            if (playerHealth)
            {
                playerHealth.OnHealthChanged -= OnHealthChanged;
                playerHealth.OnHealthChanged += OnHealthChanged;
                playerHealth.ForceSyncUI();
            }

            Refresh();
        }

        void OnDisable()
        {
            if (playerInit) playerInit.OnSnapshotChanged -= OnSnapshotChanged;
            if (playerXP) playerXP.OnProgressChanged -= OnProgressChanged;
            if (playerHealth) playerHealth.OnHealthChanged -= OnHealthChanged;
        }

        void WireToOwnedPlayer()
        {
            if (!_ownedPlayer) _ownedPlayer = FindOwnedPlayerGO();
            if (!_ownedPlayer)
            {
                D("[StatsPanelUI] No owned player found yet (will show JSON fallback).");
                return;
            }

            playerInit = _ownedPlayer.GetComponent<PlayerInit>();
            playerHealth = _ownedPlayer.GetComponent<Health>();
            playerXP = _ownedPlayer.GetComponentInChildren<PlayerExperience>(true);

            var nob = _ownedPlayer.GetComponent<NetworkObject>();
            var pp = _ownedPlayer.GetComponent<PlayerPersistence>();
            D($"[StatsPanelUI] Bound to {_ownedPlayer.name} " +
              $"NetObjId={(nob ? nob.NetworkObjectId : 0)} " +
              $"Owner={(nob ? nob.OwnerClientId : ulong.MaxValue)} " +
              $"IsOwner={(pp ? pp.IsOwner : false)}");
        }

        GameObject FindOwnedPlayerGO()
        {
            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var pp in all)
                if (pp.IsOwner) return pp.gameObject;

            // fallback if nothing is owned yet (rare/early)
            return all.Length > 0 ? all[0].gameObject : null;
        }

        void OnSnapshotChanged(Riviana.Domain.CombatSnapshot _) => Refresh();

        void OnProgressChanged(int level, int xp, int xpToNext) => Refresh();
        void OnHealthChanged(float cur, float max) => Refresh();

        void Refresh()
        {
            if (!playerInit || !statsLabel) return;

            var s = playerInit.Snapshot;

            // prefer live net health
            float hpMax = playerHealth ? playerHealth.Max : s.MaxHP;
            float hpCur = playerHealth ? playerHealth.Current : hpMax;

            D($"[StatsPanelUI] Refresh → using health cur={hpCur} max={hpMax} (hasNet={playerHealth != null})");

            float crit = Riviana.Domain.CombatMath.CritChanceFromStats(s);
            float critP = Mathf.Round(crit * 1000f) / 10f;
            float armorP = Mathf.Round(s.defence.armor * 1000f) / 10f;
            float resilP = Mathf.Round(s.defence.resilience * 1000f) / 10f;

            float apPhys = s.baseStats.str * 0.7f + s.baseStats.agi * 0.3f + s.offence.rangedPower;
            float apMag = s.baseStats.@int * 0.9f + s.offence.spellPower;
            float lvlMul = Riviana.Domain.CombatMath.LevelDamageMultiplier(s.level);

            var sb = new StringBuilder(256);
            sb.AppendLine($"<b>Level</b> {s.level}");
            sb.AppendLine($"<b>HP</b> {Mathf.RoundToInt(hpCur)} / {Mathf.RoundToInt(hpMax)}");
            sb.AppendLine();
            sb.AppendLine("<b>Base</b>");
            sb.AppendLine($"  STR {s.baseStats.str}   AGI {s.baseStats.agi}");
            sb.AppendLine($"  INT {s.baseStats.@int}  VIT {s.baseStats.vitality}");
            sb.AppendLine();
            sb.AppendLine("<b>Offence</b>");
            sb.AppendLine($"  Ranged {s.offence.rangedPower:0.0}   Spell {s.offence.spellPower:0.0}");
            sb.AppendLine($"  Crit {critP:0.0}%  CritDmg ×{s.offence.critDamageMultiplier:0.00}");
            sb.AppendLine();
            sb.AppendLine("<b>Defence</b>");
            sb.AppendLine($"  Armor {armorP:0.0}%   Resilience {resilP:0.0}%");
            sb.AppendLine("<b>Power</b>");
            sb.AppendLine($"  AP Phys {apPhys:0.0}   AP Magic {apMag:0.0}");
            sb.AppendLine($"  Level Mult ×{lvlMul:0.00}");

            statsLabel.text = sb.ToString();
        }

        static void D(string msg) => Debug.Log(msg);
    }
}
