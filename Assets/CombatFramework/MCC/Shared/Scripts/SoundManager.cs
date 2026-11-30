using System.Collections.Generic;
using UnityEngine;
namespace SoftKitty
{
    /// <summary>
    /// This module plays a sound from the Resources folder. Place your sound clips in "Resources/Sounds/"
    /// </summary>
    public class SoundManager : MonoBehaviour
    {
        #region Variables
        private static SoundManager instance;
        private static Dictionary<string, AudioClip> SoundDic = new Dictionary<string, AudioClip>();
        public AudioSource SoundPlayer;
        #endregion

        #region Internal Methods
        private void Awake()
        {
            instance = this;
            SoundDic.Clear();
        }

        private static void CreateInstance()
        {
            GameObject newObj = Instantiate(AssetLoader.instance.LoadResource<GameObject>("SoftKittyShared/SoundManager"));
            newObj.transform.position = Vector3.zero;
            newObj.transform.localScale = Vector3.one;
            instance = newObj.GetComponent<SoundManager>();
            instance.SoundPlayer.priority = SGD_Settings.Instance.AudioPriority;
        }


        public void PlaySound3D(string _soundName, Vector3 _position, float _volumn)
        {
            try
            {
                AudioSource.PlayClipAtPoint(GetClip(_soundName), _position, _volumn);
            }
            catch
            {

            }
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

        public void PlaySound2D(string _soundName, float _volumn)
        {
            try
            {
                SoundPlayer.PlayOneShot(GetClip(_soundName), _volumn);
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

        public AudioClip GetClip(string _soundName)
        {
            if (SoundDic.ContainsKey(_soundName))
            {
                return SoundDic[_soundName];
            }
            else
            {
                try
                {
                    AudioClip _clip = AssetLoader.instance.LoadResource<AudioClip>("Sounds/" + _soundName);
                    if (_clip != null)
                    {
                        SoundDic.Add(_soundName, _clip);
                        return _clip;
                    }
                }
                catch
                {
                    return null;
                }

            }
            return null;
        }
        #endregion


        /// <summary>
        /// Plays a 2D sound with the provided audio clip name
        /// </summary>
        /// <param name="_soundName"></param>
        /// <param name="_volumn"></param>
        public static void Play2D(string _soundName, float _volumn=1F)
        {
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound2D(_soundName, _volumn);
        }

        /// <summary>
        /// Plays a 2D sound with the provided audio clip
        /// </summary>
        /// <param name="_soundName"></param>
        /// <param name="_volumn"></param>
        public static void Play2D(AudioClip _clip, float _volumn = 1F)
        {
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound2D(_clip, _volumn);
        }


        /// <summary>
        /// Plays a 3D sound at the specified position using the provided audio clip name.
        /// </summary>
        /// <param name="_soundName"></param>
        /// <param name="_position"></param>
        /// <param name="_volumn"></param>
        public static void Play3D(string _soundName, Vector3 _position, float _volumn = 1F)
        {
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound3D(_soundName, _position, _volumn);
        }

        /// <summary>
        /// Plays a 3D sound at the specified position using the provided audio clip.
        /// </summary>
        /// <param name="_soundName"></param>
        /// <param name="_position"></param>
        /// <param name="_volumn"></param>
        public static void Play3D(AudioClip _clip, Vector3 _position, float _volumn = 1F)
        {
            if (instance == null)
            {
                CreateInstance();
            }
            instance.PlaySound3D(_clip, _position, _volumn);
        }


        /// <summary>
        /// In order to save performance, after playing an AudioClip,
        /// the script will keep it in memory because most likely it going to be played again later.
        /// Calling this will clear all those data to release memory.
        /// </summary>
        public static void ClearSoundCache() 
        {
            SoundDic.Clear();
        }



    }
}
