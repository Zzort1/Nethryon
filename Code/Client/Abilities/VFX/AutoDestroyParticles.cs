using UnityEngine;

public sealed class AutoDestroyParticles : MonoBehaviour
{
    private ParticleSystem _ps;

    private void Awake()
    {
        _ps = GetComponent<ParticleSystem>();
    }

    private void Update()
    {
        if (_ps == null)
        {
            Destroy(gameObject);
            return;
        }

        // if the system finished emitting AND all particles are dead
        if (!_ps.IsAlive(true))
        {
            Destroy(gameObject);
        }
    }
}