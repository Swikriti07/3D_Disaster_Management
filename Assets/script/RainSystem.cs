
using UnityEngine;
using UnityEngine.InputSystem;

public class RainSystem : MonoBehaviour
{
    [Header("Rain Particle")]
    public ParticleSystem rainParticles;

    [Header("Rain Settings")]
    public bool isRaining = false;

    [Range(0f, 1f)]
    public float intensity = 0.7f;

    public float maxEmission = 800f;

    public float CurrentRain =>
        isRaining ? intensity : 0f;

    void Update()
{
    if (Keyboard.current != null)
    {
        // Press R to start rain
        if (Keyboard.current.rKey.wasPressedThisFrame)
        {
            isRaining = true;
        }

        // Press S to stop rain
        if (Keyboard.current.sKey.wasPressedThisFrame)
        {
            isRaining = false;
        }
    }

    if (rainParticles == null) return;

    var emission = rainParticles.emission;
    emission.rateOverTime = CurrentRain * maxEmission;

    if (isRaining && !rainParticles.isPlaying)
    {
        rainParticles.Play();
    }

    if (!isRaining && rainParticles.isPlaying)
    {
        rainParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }
}
}
