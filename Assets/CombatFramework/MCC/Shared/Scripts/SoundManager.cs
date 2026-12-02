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
        private static string DefaultPath(AssetLoader owner) =>
            owner is NsLibSkillAssetLoader ? "Resources/" + DefaultKey + ".prefab" : DefaultKey;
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
            if (instance) return instance;
            var owner = AssetLoader.instance;
            string address = DefaultPath(owner);
            var prefab = owner.LoadResource<GameObject>(address);
            if (!prefab) return null;
            GameObject newObj;
            if (owner is NsLibSkillAssetLoader)
            {
                newObj = ResourceMgr.Instance.InstantiateGameObj(prefab);
                owner.ReleaseAsset(address);
            }
            else
            {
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
