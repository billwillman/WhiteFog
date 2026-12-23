using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SoftKitty
{

    public class HoverEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public RectTransform _targetGraphic;
        public bool _usePosition = false;
        public Vector2 _hoverPosition = Vector2.zero;
        public bool _useAngle = false;
        public float _hoverAngle = 0F;
        public bool _useColor = false;
        public Color _hoverColor = new Color(1F, 1F, 1F, 1F);
        public bool _useScale = false;
        public Vector3 _hoverScale = Vector3.one;
        
        [Tooltip("指针移入音效的资源路径。留空表示静音。")]
        public string _soundHover;
        [Tooltip("按下音效的资源路径。留空表示静音。")]
        public string _soundDown;
        [Tooltip("松开音效的资源路径。留空表示静音。")]
        public string _soundUp;


        #region Variables

        [HideInInspector]
        public bool isHover = false;
        Button mButton;
        Vector2 _oriPos;
        float _oriAngle;
        Color _oriColor;
        Color _oriColorSub;
        Vector3 _oriScale;
        bool inited = false;
        #endregion

        #region Internal Methods
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (mButton)
            {
                if (!mButton.interactable) return;
            }
            isHover = true;
            PlayButtonSound(_soundHover);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            isHover = false;
        }

        void Start()
        {
            Init();
        }

        void OnEnable()
        {
            Init();
        }

        private void PlayButtonSound(string address)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            if (string.IsNullOrWhiteSpace(address)) return;
            if (NsLibSkillAssetLoader.IsConfigured)
            {
                if (SkillResourceAddresses.TryGetFileName(address, out string resolved))
                    SkillSoundPlayback.Play2D(gameObject.scene, resolved, CombatClock.Now(), 0f, 1f);
                else
                    Debug.LogWarning($"[HoverEffect] 按钮音效地址必须位于顶层 Resources 且带扩展名：{address}", this);
                return;
            }

#pragma warning disable CS0618
            var clip = AssetLoader.instance.LoadResource<AudioClip>(address);
            if (!clip && !address.Contains("/")) clip = AssetLoader.instance.LoadResource<AudioClip>("Sounds/" + address);
#pragma warning restore CS0618
            SoundManager.Play2D(clip);
        }

        void Init()
        {
            if (inited)
            {
                ResetColor();
                return;
            }
            if (GetComponent<Button>()) mButton = GetComponent<Button>();
            if (_targetGraphic == null) _targetGraphic = GetComponent<RectTransform>();

            _oriPos = _targetGraphic.anchoredPosition;
            _oriAngle = _targetGraphic.localEulerAngles.z;
            _oriScale = _targetGraphic.localScale;
            _oriColor = GetColor(_targetGraphic);

            inited = true;
        }



        void OnDisable()
        {
            ResetColor();
        }

        void ResetColor()
        {
            if (!inited)
            {
                return;
            }
            isHover = false;
            if (_usePosition) _targetGraphic.anchoredPosition = _oriPos;
            if (_useAngle) _targetGraphic.localEulerAngles = new Vector3(0F, 0F, _oriAngle);
            if (_useScale) _targetGraphic.localScale = _oriScale;
            if (_useColor)
            {
                SetColor(_targetGraphic, _oriColor);
            }
        }

        void Update()
        {
            if (!inited) return;

            if (_usePosition) _targetGraphic.anchoredPosition = Vector2.Lerp(_targetGraphic.anchoredPosition, isHover ? _hoverPosition : _oriPos, Time.unscaledDeltaTime * 10F);
            if (_useAngle) _targetGraphic.localEulerAngles = new Vector3(0F, 0F, Mathf.Lerp(_targetGraphic.localEulerAngles.z, isHover ? _hoverAngle : _oriAngle, Time.unscaledDeltaTime * 10F));
            if (_useScale) _targetGraphic.localScale = Vector3.Lerp(_targetGraphic.localScale, isHover ? _hoverScale : _oriScale, Time.unscaledDeltaTime * 10F);
            if (_useColor)
            {
                SetColor(_targetGraphic, Color.Lerp(GetColor(_targetGraphic), isHover ? _hoverColor : _oriColor, Time.unscaledDeltaTime * 10F));
            }

        }

        public void ClickButton()
        {
            if (mButton) mButton.onClick.Invoke();
        }

        private Color GetColor(RectTransform _item)
        {
            if (_item.GetComponent<MaskableGraphic>())
            {
                return _item.GetComponent<MaskableGraphic>().color;
            }
            else
            {
                return Color.white;
            }
        }

        private void SetColor(RectTransform _item, Color _color)
        {
            if (_item.GetComponent<MaskableGraphic>())
            {
                _item.GetComponent<MaskableGraphic>().color = _color;
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            PlayButtonSound(_soundDown);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            PlayButtonSound(_soundUp);
        }
        #endregion
    }
}
