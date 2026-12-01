using UnityEngine;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    public sealed class SkillSoundPlayback : MonoBehaviour
    {
        private AudioSource spatialSource;
        private AudioSource flatSource;

        internal static void Play(GameObject owner, AudioClip clip, bool spatial, float volume)
        {
            if (!owner.TryGetComponent<SkillSoundPlayback>(out var playback))
                playback = owner.AddComponent<SkillSoundPlayback>();
            playback.PlayOneShot(clip, spatial, volume);
        }

        private void PlayOneShot(AudioClip clip, bool spatial, float volume)
        {
            ref AudioSource source = ref (spatial ? ref spatialSource : ref flatSource);
            if (!source)
            {
                source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = spatial ? 1f : 0f;
                source.priority = SGD_Settings.Instance.AudioPriority;
            }
            source.PlayOneShot(clip, volume * SGD_Settings.Instance.VolumeMultiplier);
        }
    }
}
