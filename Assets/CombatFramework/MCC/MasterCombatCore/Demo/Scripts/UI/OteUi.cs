using UnityEngine;
using UnityEngine.UI;

namespace SoftKitty.MasterCombatCore.Demo
{
    /// <summary>
    /// This is an example how to use OverTimeEffect class on interface.
    /// </summary>
    public class OteUi : MonoBehaviour
    {
        public Image Background;
        public Image Frame;
        public RawImage icon;
        public Text layer;
        public Image timeMask;
        private bool inited = false;
        private float duration = 1F;
        private float targetFill = 1F;
        private BaseResLoaderAsyncMono iconOwner;

        private BaseResLoaderAsyncMono EnsureIconLoader()
        {
            if (iconOwner) return iconOwner;
            var host = icon ? icon.gameObject : gameObject;
            if (!host.TryGetComponent(out iconOwner))
                iconOwner = host.AddComponent<BaseResLoaderAsyncMono>();
            return iconOwner;
        }

        public void ReleaseIcon()
        {
            if (iconOwner && icon)
            {
                iconOwner.OnDestroyObj(icon);
                iconOwner.ClearMainTexture(icon);
                icon.enabled = false;
            }
            else if (icon)
            {
                icon.texture = null;
                icon.enabled = false;
            }
        }

        public void BindIcon(OverTimeEffect _setting)
        {
            ReleaseIcon();
            if (GameSkillPaths.PresentationDisabled || _setting == null || !icon) return;
            if (_setting.iconLoadMethod == LoadMethod.DirectReference)
            {
                icon.texture = _setting.directRefIcon;
                icon.enabled = icon.texture != null;
                return;
            }

            if (SGD_Settings.Instance && SGD_Settings.Instance.CustomLoader is NsLibSkillAssetLoader)
            {
                if (_setting.TryGetIconAddress(out string address))
                {
                    var loader = EnsureIconLoader();
                    if (GameSkillPaths.UseAsyncPresentation)
                    {
                        if (!loader.LoadTextureAsync(address, icon))
                            loader.OnDestroyObj(icon);
                        icon.enabled = icon.texture != null;
                    }
                    else
                    {
                        loader.LoadMainTexture(icon, address);
                        icon.enabled = icon.texture != null;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(_setting.iconPath))
                {
                    Debug.LogWarning($"[OteUi] Buff 图标地址无效：{_setting.iconPath}", this);
                }
                return;
            }

            icon.texture = _setting.icon;
            icon.enabled = icon.texture != null;
        }

        public void Init(OverTimeEffectData _oteData)
        {
            OverTimeEffect _setting = GameManager.GetOverTimeEffect(_oteData.uid);
            BindIcon(_setting);
            if (_setting != null)
            {
                duration = Mathf.Max(_oteData.timer, _setting.duration);
                Background.color = _setting.backGroundColor;
                Frame.color = _setting.frameColor;
            }
            else
            {
                duration = _oteData.timer;
                Background.color = Color.black;
                Frame.color = Color.grey;
            }
            inited = true;
            UpdateOte(_oteData);
        }

        public void UpdateOte(OverTimeEffectData _oteData)
        {
            if (!inited) return;
            duration = Mathf.Max(_oteData.timer, duration,1F);
            targetFill=Mathf.Max(0, (duration - (_oteData.timer - 1)) / duration );
            timeMask.fillAmount = (duration - _oteData.timer) / duration;
            if (_oteData.layer > 1)
                layer.text = _oteData.layer.ToString();
            else
                layer.text = "";
        }

        private void Update()
        {
            if (!inited) return;
            if (icon && icon.enabled != (icon.texture != null))
                icon.enabled = icon.texture != null;
            timeMask.fillAmount = Mathf.MoveTowards(timeMask.fillAmount, targetFill, Time.deltaTime/ duration);
        }

        public void ReturnToPool()
        {
            ReleaseIcon();
            inited = false;
            timeMask.fillAmount = 0F;
            HealthBarManager.ReturnOteToPool(this);
        }

        private void OnDestroy()
        {
            ReleaseIcon();
        }
         
    }
}
