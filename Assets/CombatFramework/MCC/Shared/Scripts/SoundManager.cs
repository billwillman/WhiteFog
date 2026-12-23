using UnityEngine;
namespace SoftKitty
{
    /// <summary>
    /// Plays AudioClips supplied and held by the caller.
    /// </summary>
    public class SoundManager : MonoBehaviour
    {
        #region Variables
        private const string DefaultKey = "逻辑资源/Common/SoftKittyShared/SoundManager";
        private const string NsLibDefaultAddress = "Resources/" + DefaultKey + ".prefab";
        private static SoundManager instance;
        public AudioSource SoundPlayer;
        #endregion

        #region Internal Methods
        private void Awake()
        {
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private static SoundManager GetOrCreate()
        {
            if (GameSkillPaths.PresentationDisabled) return null;
            if (instance) return instance;
            GameObject newObj;
            if (NsLibSkillAssetLoader.GetOrCreateInstance() is NsLibSkillAssetLoader nsLoader)
            {
                var prefab = nsLoader.LoadResource<GameObject>(NsLibDefaultAddress);
                if (!prefab) return null;
                newObj = ResourceMgr.Instance.InstantiateGameObj(prefab);
                nsLoader.ReleaseAsset(NsLibDefaultAddress);
            }
            else
            {
#pragma warning disable CS0618
                var prefab = AssetLoader.instance.LoadResource<GameObject>(DefaultKey);
#pragma warning restore CS0618
                if (!prefab) return null;
                newObj = Instantiate(prefab);
            }
            if (!newObj) return null;
            newObj.transform.position = Vector3.zero;
            newObj.transform.localScale = Vector3.one;
            instance = newObj.GetComponent<SoundManager>();
            instance.SoundPlayer.priority = SGD_Settings.Instance.AudioPriority;
            return instance;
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
            GetOrCreate()?.PlaySound2D(_clip, _volumn);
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
            GetOrCreate()?.PlaySound3D(_clip, _position, _volumn);
        }
    }
}
