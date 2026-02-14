using System;
using System.Collections;
using System.Text;
using UnityEngine;

namespace Riviana.Client
{
    /// <summary>
    /// Minimal dev-only smoke test UI for wallet + inventory.
    /// Uses PLAYER auth for reads, SERVER auth for "add/spend/loot" (serverBearerToken must be set).
    /// </summary>
    public sealed class InventoryWalletSmokeTest : MonoBehaviour
    {
        private string _characterId;
        private bool _show = true;
        private string _lootItemId = "18";
        private string _lootAmount = "1";

        public void Init(string characterId)
        {
            _characterId = characterId;
        }

        private void OnGUI()
        {
            if (!Debug.isDebugBuild) return;
            if (string.IsNullOrEmpty(_characterId) || ServerApi.I == null) return;

            const int w = 360;
            const int h = 28;
            int x = 10;
            int y = 10;

            GUI.Box(new Rect(x - 6, y - 6, w + 12, _show ? 310 : 40), "Wallet/Inventory Smoke Test");

            if (GUI.Button(new Rect(x, y, w, h), _show ? "Hide" : "Show"))
                _show = !_show;
            y += h + 6;

            if (!_show) return;

            if (GUI.Button(new Rect(x, y, w, h), "Reload Wallet (player auth)"))
                StartCoroutine(ReloadWallet());
            y += h + 6;

            if (GUI.Button(new Rect(x, y, w, h), "Reload Inventory Page (player auth)"))
                StartCoroutine(ReloadInventory());
            y += h + 6;

            if (GUI.Button(new Rect(x, y, w, h), "Add 10 GOLD (server auth)"))
                StartCoroutine(AddGold10());
            y += h + 6;

            GUI.Label(new Rect(x, y, 90, h), "Loot ItemId:");
            _lootItemId = GUI.TextField(new Rect(x + 90, y, 120, h), _lootItemId);
            GUI.Label(new Rect(x + 220, y, 70, h), "Amount:");
            _lootAmount = GUI.TextField(new Rect(x + 290, y, 70, h), _lootAmount);
            y += h + 6;

            if (GUI.Button(new Rect(x, y, w, h), "Loot Item (server auth)"))
                StartCoroutine(LootItemFromFields());
            y += h + 6;

            if (GUI.Button(new Rect(x, y, w, h), "Loot Random Item (server auth)"))
                StartCoroutine(LootRandomItem());
            y += h + 6;

            GUI.Label(new Rect(x, y, w, 60),
                "Note: Add/Spend/Loot endpoints require ROLE_SERVICE/ROLE_SERVER.\n" +
                "So this only works if your Unity host/dedicated server has serverBearerToken configured.");
        }

        private IEnumerator ReloadWallet()
        {
            yield return ServerApi.I.Player.GetWallet(_characterId,
                balances =>
                {
                    var sb = new StringBuilder();
                    sb.Append($"[Wallet] Reload ok ({balances?.Count ?? 0}): ");
                    if (balances != null)
                    {
                        for (int i = 0; i < balances.Count; i++)
                        {
                            var b = balances[i];
                            sb.Append($"{b.currencyCode}={b.amount}");
                            if (i < balances.Count - 1) sb.Append(", ");
                        }
                    }
                    Debug.Log(sb.ToString());
                    RefreshInventoryUi();
                },
                err => Debug.LogWarning("[Wallet] Reload failed: " + err));
        }

        private IEnumerator ReloadInventory()
        {
            yield return ServerApi.I.Player.GetInventoryPage(_characterId, "BAG_MAIN", null, 200,
                page =>
                {
                    int count = page?.items != null ? page.items.Length : 0;
                    Debug.Log($"[Inventory] Reload ok container={page?.containerCode} count={count} nextAfter={page?.nextAfterPositionId}");
                    RefreshInventoryUi();
                },
                err => Debug.LogWarning("[Inventory] Reload failed: " + err));
        }

        private IEnumerator AddGold10()
        {
            var req = new ServerApi.WalletMutationRequest
            {
                currencyItemId = 4, // GOLD in your seed
                amount = 10,
                reasonCode = "UNITY_TEST",
                refId = "btn_add_gold"
            };

            yield return ServerApi.I.Server.WalletAdd(_characterId, req,
                ok: () =>
                {
                    Debug.Log("[Wallet] Add 10 GOLD ok");
                    StartCoroutine(ReloadWallet());
                },
                fail: err => Debug.LogWarning("[Wallet] Add 10 GOLD failed: " + err));
        }

        private IEnumerator LootItemFromFields()
        {
            if (!long.TryParse(_lootItemId, out var itemId))
            {
                Debug.LogWarning("[Loot] Invalid itemId.");
                yield break;
            }

            if (!long.TryParse(_lootAmount, out var amount) || amount <= 0)
            {
                Debug.LogWarning("[Loot] Invalid amount.");
                yield break;
            }

            yield return LootItem(itemId, amount, "btn_loot_item");
        }

        private IEnumerator LootRandomItem()
        {
            long itemId = UnityEngine.Random.Range(1, 101);
            long amount = UnityEngine.Random.Range(1, 6);
            yield return LootItem(itemId, amount, "btn_loot_random");
        }

        private IEnumerator LootItem(long itemId, long amount, string reason)
        {
            var req = new ServerApi.InventoryLootRequest
            {
                itemId = itemId,
                amount = amount
            };

            yield return ServerApi.I.Server.InventoryLoot(_characterId, req,
                ok: () =>
                {
                    Debug.Log($"[Loot] Add itemId={itemId} amount={amount} ok ({reason})");
                    StartCoroutine(ReloadInventory());
                },
                fail: err => Debug.LogWarning($"[Loot] Add itemId={itemId} amount={amount} failed: " + err));
        }

        private static void RefreshInventoryUi()
        {
            var uis = FindObjectsByType<Riviana.Client.UI.InventoryIconSmokeUI>(FindObjectsSortMode.None);
            if (uis == null || uis.Length == 0) return;

            for (int i = 0; i < uis.Length; i++)
                uis[i].Refresh();
        }
    }
}
