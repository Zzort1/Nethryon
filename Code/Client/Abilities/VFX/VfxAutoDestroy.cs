using UnityEngine;
public sealed class VfxAutoDestroy : MonoBehaviour
{
    ParticleSystem _root;
    void Awake() => _root = GetComponent<ParticleSystem>();
    System.Collections.IEnumerator Start()
    {
        if (_root == null) { Destroy(gameObject, 2f); yield break; }
        // wait until all child particle systems are done
        while (_root.IsAlive(true)) yield return null;
        Destroy(gameObject);
    }
}