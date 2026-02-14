using UnityEngine;

public class GameSceneSpawner : MonoBehaviour
{
    public Transform spawnPoint;

    void Start()
    {
        if (GameState.Instance == null)
        {
            Debug.LogWarning("GameState not found. Did you start from Lobby?");
            return;
        }

        var prefab = GameState.Instance.GetSelectedPrefab();
        var player = Instantiate(prefab, spawnPoint.position, Quaternion.identity);
        // apply the chosen color
        foreach (var r in player.GetComponentsInChildren<Renderer>())
        {
            r.material = new Material(r.material);
            r.material.color = GameState.Instance.selectedColor;
        }
    }
}
