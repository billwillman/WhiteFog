using UnityEngine;
namespace SoftKitty
{
    /// <summary>
    /// Plays AudioClips supplied and held by the caller.
    /// </summary>
    public class SoundManager : MonoBehaviour
    {
        #region Variables
        private static SoundManager instance;
        public AudioSource SoundPlayer;
        #endregion

        #region Internal Methods
        private void Awake()
        {
            instance = this;
        }

        private static void CreateInstance()
        {
            GameObject newObj = Instantiate(AssetLoader.instance.LoadResource<GameObject>("SoftKittyShared/SoundManager"));
            newObj.transform.position = Vector3.zero;
            newObj.transform.localScale = Vector3.one;
            instance = newObj.GetComponent<SoundManager>();
            instance.SoundPlayer.priority = SGD_Settings.Instance.AudioPriority;
        }


        public void PlaySound3D(AudioClip _clip, Vector3 _position, float _volumn)
        {
            try
            {
                AudioSource.PlayClipAtPoint(_clip, _position, _volumn);
            }
            catch
            {

            }
        }

        public void PlaySound2D(AudioClip _clip, float _volumn)
        {
            try
            {
                SoundPlayer.PlayOneShot(_clip, _volumn);
            }
            catch
            {

            }
        }

        #endregion


        /// <summary>
        /// Plays a 2D sound with the provided audio clip
        /// </summary>
        /// <param name="_clip"></param>
        /// <param name="_volumn"></param>
        public static void Play2D(AudioClip _clip, float _volumn = 1F)
        {
            if (!_clip) return;
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound2D(_clip, _volumn);
        }


        /// <summary>
        /// Plays a 3D sound at the specified position using the provided audio clip.
        /// </summary>
        /// <param name="_clip"></param>
        /// <param name="_position"></param>
        /// <param name="_volumn"></param>
        public static void Play3D(AudioClip _clip, Vector3 _position, float _volumn = 1F)
        {
            if (!_clip) return;
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound3D(_clip, _position, _volumn);
        }
    }
}
