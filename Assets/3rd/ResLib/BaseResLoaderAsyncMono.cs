using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using Utils;
using NsLib.ResMgr;

//namespace NsLib.ResMgr {

    //[XLua.LuaCallCSharp]
    public enum BaseResLoaderAsyncType {
        SpriteRenderMainTexture = 0,
		SpriteRenderMaterial,
        MeshRenderMainTexture,
		MeshRenderMaterial,
        UITextureMainTexture,
        UITextureShader,
        UISpriteMainTexture,
        UI2DSpriteMainTexture,
        UI2DSpriteShader,
        UITextFont,
        UIRawImageTexture,
        AnimatorController,
        TextMeshFont,
		NGUIUIFontFont,
		NGUIUISpriteAtlas,
        FairyGUIPackage,
        ScriptObject,
        LoadScene, // 可加载SCENE也可只加载SCENE的AB和依赖AB
        PrefabAsset,
        AudioClipAsset,
        LineRenderMaterial,
        AnimationClipAsset,
    }

    //[XLua.LuaCallCSharp]
    public class BaseResLoaderAsyncMono : BaseResLoader, IBaseResLoaderAsyncListener {
        private bool m_IsAppQuit = false;
        private static int m_GlobalUUID = 0;
        private int m_UUID = 0;
        private short m_GlobalSubID = 0;

        private LinkedList<INoLockPoolNode<ListenerLoaderNode>> m_LoadingList = null;

        private const string DefaultAudioSlot = "__default__";
        private const string AudioSlotPrefix = "__AudioSlot:";
        private const string OneShotPrefix = "__AudioOneShot:";

        private sealed class AudioSlot {
            public AudioSource source;
            public int voice;

            public void Stop() {
                int previousVoice = voice;
                voice = 0;
                DirectAudioLeaseRegistry.StopVoice(previousVoice);
                if (source) {
                    source.Stop();
                    source.clip = null;
                }
            }
        }

        private sealed class PendingPlayback {
            public AudioSource source;
            public bool autoPlay, loop;
            public float volume, pitch;
            public List<Vector2> oneShots;
        }

        private readonly Dictionary<string, AudioSlot> namedAudio = new Dictionary<string, AudioSlot>();
        private readonly Dictionary<int, AudioSlot> externalAudio = new Dictionary<int, AudioSlot>();
        private readonly Queue<int> oneShotVoices = new Queue<int>();
        private AudioSource oneShotSource;
        private readonly Dictionary<ulong, PendingPlayback> pendingPlayback = new Dictionary<ulong, PendingPlayback>();
        private readonly Dictionary<ulong, UnityWebRequest> directRequests = new Dictionary<ulong, UnityWebRequest>();
        // A callback may clear the slot or synchronously finish a newer load before returning.
        private readonly Dictionary<ResKey, ulong> deliveringAudio = new Dictionary<ResKey, ulong>();

        private int MakeGlobalSubID() {
            return ++m_GlobalSubID;
        }

		protected bool AddLoadingNode(string fileName, ulong subID, UnityEngine.Object obj, bool isMatInst, string resName = "", string tag = "") {
            if (obj == null)
                return false;
			var node = ListenerLoaderNode.CreateNode(fileName, subID, obj, isMatInst, resName, tag);
            if (node != null) {
                if (m_LoadingList == null)
                    m_LoadingList = new LinkedList<INoLockPoolNode<ListenerLoaderNode>>();
                m_LoadingList.AddLast(node.PPoolNode);
                return true;
            }
            return false;
        }

        protected virtual void Awake() {
            EnsureAsyncListenerRegistered();
        }

        private void EnsureAsyncListenerRegistered() {
            if (m_UUID == 0)
                m_UUID = ++m_GlobalUUID;
            BaseResLoaderAsyncMgr.GetInstance()?.RegListener(this);
        }

        public int UUID {
            get {
                return m_UUID;
            }
        }

		public override void ClearAllResources()
		{
            deliveringAudio.Clear();
            StopAllAudios();
			if (!m_IsAppQuit) {
				var mgr = BaseResLoaderAsyncMgr.GetInstance();
				if (mgr != null)
					mgr.RemoveListener(this);

			}
            while (m_LoadingList != null && m_LoadingList.First != null)
                DisposeLoadingNode((ListenerLoaderNode)m_LoadingList.First.Value);

			base.ClearAllResources ();
		}

        private void DisposeLoadingNode(ListenerLoaderNode node) {
            ulong id = node.SubID;
            node.Dispose();
            pendingPlayback.Remove(id);
            if (directRequests.TryGetValue(id, out var request)) {
                directRequests.Remove(id);
                try { request.Abort(); }
                finally { request.Dispose(); }
            }
        }

        // 清除所有OBJ的正在异步加载的队列
        public bool ClearAllLoadingAsync(UnityEngine.Object obj) {
            if (obj == null)
                return false;
            return RemoveSUBID(obj.GetInstanceID());
        }

        public bool HasLoadingAsync(UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName = null) {
            if (obj == null || m_LoadingList == null || m_LoadingList.Count == 0)
                return false;
            int targetId = obj.GetInstanceID();
            var node = m_LoadingList.First;
            while (node != null) {
                if (node.Value != null) {
                    var n = node.Value as ListenerLoaderNode;
                    if (n != null) {
                        ulong id = n.SubID;
                        if (GetIntSubID(id) == targetId && GetSubType(id) == asyncType &&
                            (resName == null || string.Equals(n.resName ?? string.Empty, resName, System.StringComparison.Ordinal))) {
                            return true;
                        }
                    }
                }
                node = node.Next;
            }
            return false;
        }

        protected bool RemoveSUBID(int subID) {
            if (m_LoadingList == null)
                return false;
            bool ret = false;
            var node = m_LoadingList.First;
            while (node != null) {
                var next = node.Next;
                if (node.Value != null) {
                    var n = node.Value as ListenerLoaderNode;
					ulong ID = n.SubID;
                    
                    if (GetIntSubID(ID) == subID) {
                        DisposeLoadingNode(n);
                        ret = true;
                    }
                }
                node = next;
            }

            return ret;

        }

		private bool RemoveSUBID(string fileName, int subID, BaseResLoaderAsyncType asyncType, out bool isSame, bool isRemoveExists = true, string resName = "") {
			isSame = false;
            if (m_LoadingList == null)
                return false;
            var node = m_LoadingList.First;
            while (node != null) {
                var next = node.Next;
                if (node.Value != null) {
                    var n = node.Value as ListenerLoaderNode;
					ulong ID = n.SubID;

                    if (GetIntSubID(ID) == subID && GetSubType(ID) == asyncType &&
                        (asyncType == BaseResLoaderAsyncType.LoadScene || string.Equals(n.resName ?? string.Empty,
                            resName ?? string.Empty, System.StringComparison.Ordinal))) {
						isSame = string.Compare (fileName, n.fileName, true) == 0;
						if (isSame)
							return false;

                        if (isRemoveExists) {
                            DisposeLoadingNode(n);
                            return true;
                        }
                    }
                }
                node = next;
            }

            return false;
        }

		public void _OnLoadFail (ulong subID)
		{
			bool isMatInst;
			string resName, tag;
			RemoveSubID (subID, out isMatInst, out resName, out tag);
		}

		protected UnityEngine.Object RemoveSubID(ulong subID, out bool isMatInst, out string resName, out string tag) {
            isMatInst = false;
			resName = string.Empty;
			tag = string.Empty;
            if (m_LoadingList == null)
                return null;
            var node = m_LoadingList.First;
            while (node != null) {
                var next = node.Next;
                if (node.Value != null) {
                    var n = node.Value as ListenerLoaderNode;
                    if (n.SubID == subID) {
                        UnityEngine.Object ret = n.obj;
                        isMatInst = n.isMatInst;
						resName = n.resName;
						tag = n.tag;
                        DisposeLoadingNode(n);
                        return ret;
                    }
                }
                node = next;
            }

            return null;
        }

        private int GetIntSubID(ulong subID) {
            int ret = (int)(subID & 0x00000000FFFFFFFF);
            return ret;
        }

		private BaseResLoaderAsyncType GetSubType(ulong subID) {
            BaseResLoaderAsyncType ret = (BaseResLoaderAsyncType)((subID >> 32) & 0xFFFF);
            return ret;
        }

        private ulong MakeLongSubID(int subID, BaseResLoaderAsyncType asyncType) {
			ulong v1 = (ulong)subID & 0xFFFFFFFF;
			ulong v2 = ((ulong)asyncType & 0xFFFF) << 32;
			ulong v3 = ((ulong)MakeGlobalSubID () & 0xFFFF) << 48;
			ulong ret = (v1 | v2 | v3);
			return ret;
        }

		protected int ReMake(string fileName, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, bool isMatInst, out ulong id, string resName = "", string tag = "", bool isRemoveExists = true) {
            id = 0;
            if (obj == null)
                return -1;
            int subID = obj.GetInstanceID();
            EnsureAsyncListenerRegistered();
            if (asyncType == BaseResLoaderAsyncType.AudioClipAsset)
                deliveringAudio.Remove(CreateKey(subID, typeof(AudioClip), resName ?? string.Empty));
			bool isSame;
			RemoveSUBID(fileName, subID, asyncType, out isSame, isRemoveExists, resName);
			if (!isSame) {
				id = MakeLongSubID (subID, asyncType);
				if (AddLoadingNode (fileName, id, obj, isMatInst, resName, tag))
					return 1;
				return -1;
			}
            if (asyncType == BaseResLoaderAsyncType.AudioClipAsset)
                id = FindAudioLoad(subID, resName).SubID;
            return 0;
        }

        private ListenerLoaderNode FindAudioLoad(int instanceId, string resName) {
            if (m_LoadingList != null) {
                foreach (ListenerLoaderNode node in m_LoadingList) {
                    if (GetIntSubID(node.SubID) == instanceId && GetSubType(node.SubID) == BaseResLoaderAsyncType.AudioClipAsset &&
                        string.Equals(node.resName ?? string.Empty, resName ?? string.Empty, System.StringComparison.Ordinal))
                        return node;
                }
            }
            return null;
        }

        protected override void OnBeforeClearResourceSlot(int instanceId, System.Type resType, string resName) {
            if (resType == typeof(AudioClip))
                CancelAudioLoad(instanceId, resName);
            base.OnBeforeClearResourceSlot(instanceId, resType, resName);
        }

        private void CancelAudioLoad(int instanceId, string resName) {
            deliveringAudio.Remove(CreateKey(instanceId, typeof(AudioClip), resName));
            var node = FindAudioLoad(instanceId, resName);
            if (node != null)
                DisposeLoadingNode(node);
        }

        public override ResDirectAudioAsset LoadDirectAudioIfMapped(ICustomLoaderEvent target, string fileName, string resName = "", string resTag = "") {
            if (string.IsNullOrEmpty(fileName) || target == null || target.CustomLoaderBehaviour == null)
                return null;
            var handle = RetainMappedAudio(fileName);
            if (handle != null) {
                int instanceId = target.CustomLoaderBehaviour.GetInstanceID();
                CancelAudioLoad(instanceId, resName);
                SetResource(instanceId, handle, typeof(AudioClip), resName, resTag);
            }
            return handle;
        }

        void OnApplicationQuit() {
            m_IsAppQuit = true;
        }

        /*----------------------------------- 归属负责这些控件异步的，在这些控件被外部删除，请调用这个 ---------------------------*/
        // 外面释放控件的时候要通知，否则会出现列表Obj为NULL情况，特别注意。。。。需要手动回调一下
        public bool OnDestroyObj(UnityEngine.Object obj) {
            return ClearAllLoadingAsync(obj);
        }

        /*----------------------------------- 主动触发异步加载 -------------------------------------------------------------*/

        public bool LoadFairyGUIPackTextAssetAsync(string fileName, MonoBehaviour obj, int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null)
            return false;
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null) {
            ulong id;
            int rk = ReMake(fileName, obj, BaseResLoaderAsyncType.FairyGUIPackage, false, out id, string.Empty, string.Empty, false);
            if (rk < 0)
                return false;
            if (rk == 0)
                return true;

            if (mgr.LoadTextAssetAsync(fileName, this, id, loadPriority))
                return true;
            _OnLoadFail(id);
        }
        return false;
    }

        public bool LoadFontAsync(string fileName, TextMesh obj, int loadPriority = 0) {
            if (string.IsNullOrEmpty(fileName) || obj == null)
                return false;
            var mgr = BaseResLoaderAsyncMgr.GetInstance();
            if (mgr != null) {
                ulong id;
                int rk = ReMake(fileName, obj, BaseResLoaderAsyncType.TextMeshFont, false, out id);
                if (rk < 0)
                    return false;
                if (rk == 0)
                    return true;

                if (mgr.LoadFontAsync(fileName, this, id, loadPriority))
                    return true;
                _OnLoadFail(id);
            }

            return false;
        }

    public bool LoadFontAsync(string fileName, UnityEngine.UI.Text obj, int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null)
            return false;
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null) {
            ulong id;
            int rk = ReMake(fileName, obj, BaseResLoaderAsyncType.UITextFont, false, out id);
            if (rk < 0)
                return false;
            if (rk == 0)
                return true;

            if (mgr.LoadFontAsync(fileName, this, id, loadPriority))
                return true;
            _OnLoadFail(id);
        }

        return false;
    }

    public bool LoadPrefabAsync(string fileName, ICustomLoaderEvent obj, string resName = "", string tag = "", int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null || obj.CustomLoaderBehaviour == null)
            return false;
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr == null) return false;
        ulong id;
        int rk = ReMake(fileName, obj.CustomLoaderBehaviour, BaseResLoaderAsyncType.PrefabAsset, false, out id, resName, tag);
        if (rk < 0) return false;
        if (rk == 0) return true;
        if (mgr.LoadPrefabAsync(fileName, this, id, loadPriority)) return true;
        _OnLoadFail(id);
        return false;
    }

    public bool LoadAudioClipAsync(string fileName, ICustomLoaderEvent obj, string resName = "", string tag = "", int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null || obj.CustomLoaderBehaviour == null)
            return false;
        var behaviour = obj.CustomLoaderBehaviour;
        int rk = ReMake(fileName, behaviour, BaseResLoaderAsyncType.AudioClipAsset, false, out ulong id, resName, tag);
        if (rk < 0) return false;
        if (rk == 0) return true;

        var proxy = MiniGame_ResProxyMgr.Instance;
        if (proxy != null && proxy.TryResolveDirectAudio(fileName, out string url, out string localPath, out string md5)) {
            if (obj is IDirectAudioLoaderSupport support && support.PreferDirectAudioUrl) {
                var asset = DirectAudioLeaseRegistry.Retain(fileName, url, localPath, md5);
                RemoveSubID(id, out _, out string slotName, out string slotTag);
                if (asset == null)
                    return false;
                bool stored = false;
                try {
                    if (AcceptDirectAudio(obj, behaviour, asset, id, slotName, slotTag)) {
                        SetResource(behaviour.GetInstanceID(), asset, typeof(AudioClip), slotName, slotTag);
                        stored = true;
                    }
                } finally {
                    if (!stored)
                        DirectAudioLeaseRegistry.Release(asset);
                }
                return true;
            }
            return DownloadDirectClip(string.IsNullOrEmpty(localPath) ? url : localPath, id, obj);
        }
        return StartBundleAudioLoad(fileName, id, loadPriority);
    }

    private bool StartBundleAudioLoad(string fileName, ulong id, int loadPriority) {
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null && mgr.LoadAudioClipAsync(fileName, this, id, loadPriority))
            return true;
        _OnLoadFail(id);
        return false;
    }

    private bool DownloadDirectClip(string path, ulong id, ICustomLoaderEvent receiver) {
        try {
            string uri = path.Contains("://") ? path : new System.Uri(System.IO.Path.GetFullPath(path)).AbsoluteUri;
            var request = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.UNKNOWN);
            directRequests.Add(id, request);
            request.SendWebRequest().completed += _ => {
                if (!directRequests.TryGetValue(id, out var active) || !ReferenceEquals(active, request))
                    return;
                directRequests.Remove(id);
                AudioClip clip = null;
                try {
                    if (request.result == UnityWebRequest.Result.Success)
                        clip = DownloadHandlerAudioClip.GetContent(request);
                } finally {
                    request.Dispose();
                    _OnDirectWebAudioClipLoaded(clip, id, receiver);
                }
            };
            return true;
        } catch (System.Exception ex) {
            _OnLoadFail(id);
            Debug.LogException(ex);
            return false;
        }
    }

    private bool AcceptDirectAudio(ICustomLoaderEvent receiver, UnityEngine.Object owner, UnityEngine.Object audio,
        ulong id, string resName, string tag) {
        if (!this || !owner || receiver == null)
            return false;
        var key = CreateKey(owner.GetInstanceID(), typeof(AudioClip), resName);
        FindResValue(key, out var before);
        var previousObject = before?.obj;
        deliveringAudio[key] = id;
        try {
            if (!receiver.OnLoaded(audio, BaseResLoaderAsyncType.AudioClipAsset, resName, tag) ||
                !this || !owner || !receiver.CustomLoaderBehaviour ||
                !deliveringAudio.TryGetValue(key, out var current) || current != id)
                return false;
            FindResValue(key, out var after);
            return ReferenceEquals(previousObject, after?.obj);
        } finally {
            if (deliveringAudio.TryGetValue(key, out var current) && current == id)
                deliveringAudio.Remove(key);
        }
    }

    protected bool _OnDirectWebAudioClipLoaded(AudioClip target, ulong subID, ICustomLoaderEvent explicitReceiver = null) {
        if (target == null) {
            _OnLoadFail(subID);
            return false;
        }
        var owner = RemoveSubID(subID, out _, out string resName, out string tag);
        var receiver = explicitReceiver ?? (owner as ICustomLoaderEvent);
        bool stored = false;
        try {
            if (!AcceptDirectAudio(receiver, owner, target, subID, resName, tag))
                return false;
            RegisterDirectDownloadedAudioClip(target);
            SetResource<AudioClip>(owner, target, resName, tag);
            stored = true;
            return true;
        } finally {
            if (!stored) {
                UnregisterDirectDownloadedAudioClip(target);
                DestroyDownloadedAudioClip(target);
            }
        }
    }

    private AudioSource CreatePlaybackSource() {
        var source = CachedGameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        return source;
    }

    public bool PlayAudioAsync(string fileName, float volume = 1f, float pitch = 1f, bool loop = false,
        string slotKey = "", int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName))
            return false;
        var asset = RetainMappedAudio(fileName);
        if (string.IsNullOrEmpty(slotKey) && !loop)
            return PlayUnnamedAudio(fileName, asset, volume, pitch, loadPriority);

        string key = string.IsNullOrEmpty(slotKey) ? DefaultAudioSlot : slotKey;
        string resName = AudioSlotPrefix + key;
        if (!namedAudio.TryGetValue(key, out var slot)) {
            slot = new AudioSlot();
            namedAudio.Add(key, slot);
        }
        slot.Stop();
        if (asset != null)
            return SetDirectPlayback(GetInstanceID(), resName, fileName, asset, slot, true, loop, volume, pitch);
        if (!slot.source)
            slot.source = CreatePlaybackSource();
        return QueuePlayback(fileName, this, resName, slot.source, true, loop, volume, pitch, false, loadPriority);
    }

    private bool PlayUnnamedAudio(string fileName, ResDirectAudioAsset asset, float volume, float pitch, int loadPriority) {
        string resName = OneShotPrefix + (asset != null ? FileListDataLoader.NormalizeRawLogicalKey(fileName) :
            fileName.Trim().Replace('\\', '/').ToLowerInvariant());
        if (asset != null) {
            CancelAudioLoad(GetInstanceID(), resName);
            SetResource(GetInstanceID(), asset, typeof(AudioClip), resName, fileName);
            int token = DirectAudioLeaseRegistry.Play(asset, volume, pitch, false);
            if (token <= 0)
                return false;
            if (oneShotVoices.Count == 64)
                DirectAudioLeaseRegistry.StopVoice(oneShotVoices.Dequeue());
            oneShotVoices.Enqueue(token);
            return true;
        }
        if (!oneShotSource)
            oneShotSource = CreatePlaybackSource();
        if (FindResValue(GetInstanceID(), typeof(AudioClip), out var cached, resName) &&
            cached.obj is AudioClip clip && clip != null) {
            oneShotSource.pitch = pitch;
            oneShotSource.PlayOneShot(clip, volume);
            return true;
        }
        return QueuePlayback(fileName, this, resName, oneShotSource, true, false, volume, pitch, true, loadPriority);
    }

    public bool SetAsync(AudioSource source, string fileName, bool autoPlay = true, bool loop = false,
        float volume = 1f, float pitch = 1f, int loadPriority = 0) {
        if (!source || string.IsNullOrEmpty(fileName))
            return false;
        int instanceId = source.GetInstanceID();
        if (!externalAudio.TryGetValue(instanceId, out var slot)) {
            slot = new AudioSlot();
            externalAudio.Add(instanceId, slot);
        }
        slot.source = source;
        slot.Stop();
        var asset = RetainMappedAudio(fileName);
        if (asset != null)
            return SetDirectPlayback(instanceId, string.Empty, fileName, asset, slot, autoPlay, loop, volume, pitch);
        return QueuePlayback(fileName, source, string.Empty, source, autoPlay, loop, volume, pitch, false, loadPriority);
    }

    private bool SetDirectPlayback(int ownerId, string resName, string fileName, ResDirectAudioAsset asset,
        AudioSlot slot, bool autoPlay, bool loop, float volume, float pitch) {
        CancelAudioLoad(ownerId, resName);
        SetResource(ownerId, asset, typeof(AudioClip), resName, fileName);
        if (autoPlay)
            slot.voice = DirectAudioLeaseRegistry.Play(asset, volume, pitch, loop);
        return !autoPlay || slot.voice > 0;
    }

    private bool QueuePlayback(string fileName, UnityEngine.Object owner, string resName, AudioSource source,
        bool autoPlay, bool loop, float volume, float pitch, bool oneShot, int loadPriority) {
        int rk = ReMake(fileName, owner, BaseResLoaderAsyncType.AudioClipAsset, false, out ulong id, resName, fileName);
        if (rk < 0)
            return false;
        if (!pendingPlayback.TryGetValue(id, out var playback)) {
            playback = new PendingPlayback();
            pendingPlayback.Add(id, playback);
        }
        playback.source = source;
        if (oneShot) {
            if (playback.oneShots == null)
                playback.oneShots = new List<Vector2>();
            playback.oneShots.Add(new Vector2(volume, pitch));
        } else {
            playback.autoPlay = autoPlay;
            playback.loop = loop;
            playback.volume = volume;
            playback.pitch = pitch;
        }
        return rk == 0 || StartBundleAudioLoad(fileName, id, loadPriority);
    }

    public void StopAudio(string slotKey = "") {
        if (!string.IsNullOrEmpty(slotKey)) {
            StopNamedAudio(slotKey);
            return;
        }
        StopNamedAudio(DefaultAudioSlot);
        while (oneShotVoices.Count > 0)
            DirectAudioLeaseRegistry.StopVoice(oneShotVoices.Dequeue());
        if (oneShotSource) {
            oneShotSource.Stop();
            oneShotSource.clip = null;
        }
        ClearPlaybackSlots(OneShotPrefix);
    }

    private void ClearPlaybackSlots(string prefix) {
        int id = GetInstanceID();
        var names = new HashSet<string>();
        CollectAudioSlotNames(id, prefix, names);
        if (m_LoadingList != null)
            foreach (ListenerLoaderNode node in m_LoadingList)
                if (GetIntSubID(node.SubID) == id && GetSubType(node.SubID) == BaseResLoaderAsyncType.AudioClipAsset &&
                    node.resName != null && node.resName.StartsWith(prefix, System.StringComparison.Ordinal))
                    names.Add(node.resName);
        foreach (string name in names)
            SetResource(id, null, typeof(AudioClip), name);
    }

    private void StopNamedAudio(string key) {
        if (namedAudio.TryGetValue(key, out var slot)) {
            namedAudio.Remove(key);
            slot.Stop();
            DestroyPlaybackSource(slot.source);
        }
        SetResource(GetInstanceID(), null, typeof(AudioClip), AudioSlotPrefix + key);
    }

    private static void DestroyPlaybackSource(AudioSource source) {
        if (!source)
            return;
        if (Application.isPlaying)
            Destroy(source);
        else
            DestroyImmediate(source);
    }

    public void StopAudio(AudioSource source) {
        if (!source)
            return;
        int id = source.GetInstanceID();
        if (!externalAudio.ContainsKey(id)) {
            source.Stop();
            source.clip = null;
        }
        StopExternalAudio(id);
    }

    private void StopExternalAudio(int id) {
        if (externalAudio.TryGetValue(id, out var slot)) {
            externalAudio.Remove(id);
            slot.Stop();
        }
        SetResource(id, null, typeof(AudioClip), string.Empty);
    }

    public void StopAllAudios() {
        StopAudio();
        if (namedAudio.Count > 0)
            foreach (string key in new List<string>(namedAudio.Keys))
                StopNamedAudio(key);
        ClearPlaybackSlots(AudioSlotPrefix);
        if (externalAudio.Count > 0)
            foreach (int id in new List<int>(externalAudio.Keys))
                StopExternalAudio(id);
    }

    protected override void OnDestroy() {
        if (!bClearAllResourcesOnDestroy) {
            StopAllAudios();
            if (directRequests.Count > 0)
                foreach (ulong id in new List<ulong>(directRequests.Keys))
                    _OnLoadFail(id);
        }
        base.OnDestroy();
        DestroyPlaybackSource(oneShotSource);
    }

    public bool LoadAnimationClipAsync(string fileName, ICustomLoaderEvent obj, string resName = "", string tag = "", int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null || obj.CustomLoaderBehaviour == null)
            return false;
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr == null) return false;
        ulong id;
        int rk = ReMake(fileName, obj.CustomLoaderBehaviour, BaseResLoaderAsyncType.AnimationClipAsset, false, out id, resName, tag);
        if (rk < 0) return false;
        if (rk == 0) return true;
        if (mgr.LoadAnimationClipAsync(fileName, this, id, loadPriority)) return true;
        _OnLoadFail(id);
        return false;
    }

    public bool LoadScriptObjectAsync(string fileName, ICustomLoaderEvent obj, string resName = "", string tag = "", int loadPriority = 0) {
        if (string.IsNullOrEmpty(fileName) || obj == null || obj.CustomLoaderBehaviour == null)
            return false;
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null) {
            ulong id;
            int rk = ReMake(fileName, obj.CustomLoaderBehaviour, BaseResLoaderAsyncType.ScriptObject, false, out id, resName, tag);
            if (rk < 0)
                return false;
            if (rk == 0)
                return true;
            if (mgr.LoadScriptObjectAsync(fileName, this, id, loadPriority))
                return true;
            _OnLoadFail(id);
        }
        return false;
    }

        public bool LoadAniControllerAsync(string fileName, Animator obj, int loadPriority = 0) {
            if (string.IsNullOrEmpty(fileName) || obj == null)
                return false;
            var mgr = BaseResLoaderAsyncMgr.GetInstance();
            if (mgr != null) {
                ulong id;
                int rk = ReMake(fileName, obj, BaseResLoaderAsyncType.AnimatorController, false, out id);
                if (rk < 0)
                    return false;
                if (rk == 0)
                    return true;

                if (mgr.LoadAniControllerAsync(fileName, this, id, loadPriority))
                    return true;
                _OnLoadFail(id);
            }

            return false;
        }

    // 加载主场景（非ADD场景）
    public bool LoadMainSceneABAsync(string sceneName, bool isInterAB = true, int loadPriority = 0) {
        if (string.IsNullOrEmpty(sceneName))
            return false;
        if (isInterAB) {
            if (string.Compare(m_CurrentMainSceneAB, sceneName, true) == 0)
                return true;
        }
        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null) {
            ulong id;
            int rk = ReMake(sceneName, this, BaseResLoaderAsyncType.LoadScene, false, out id, sceneName, isInterAB ? "onlyAB" : string.Empty);
            if (rk < 0)
                return false;
            if (rk == 0)
                return true;
            bool ret = mgr.LoadMainSceneABAsync(sceneName, this, id, isInterAB, loadPriority);
            if (ret) {
                ClearMainSceneAB();
                m_CurrentMainSceneAB = sceneName;
                return true;
            }
            _OnLoadFail(id);
        }
        return false;
    }

    // 加载
    public bool LoadMainTextureAsync(string fileName, SpriteRenderer renderer, bool isMatInst = false, int loadPriority = 0) {
            if (renderer == null || string.IsNullOrEmpty(fileName))
                return false;

            var mgr = BaseResLoaderAsyncMgr.GetInstance();
            if (mgr != null) {
				ulong id;
				int rk = ReMake (fileName, renderer, BaseResLoaderAsyncType.SpriteRenderMainTexture, isMatInst, out id, _cMainTex);
				if (rk < 0)
                    return false;
				if (rk == 0)
					return true;
				
                if (mgr.LoadTextureAsync(fileName, this, id, loadPriority))
                    return true;
                _OnLoadFail(id);
            }
            return false;
        }

    public bool LoadTextureAsync(string fileName, UnityEngine.UI.RawImage renderer, int loadPriority = 0) {
        if (renderer == null || string.IsNullOrEmpty(fileName))
            return false;

        var mgr = BaseResLoaderAsyncMgr.GetInstance();
        if (mgr != null) {
            ulong id;
            int rk = ReMake(fileName, renderer, BaseResLoaderAsyncType.UIRawImageTexture, false, out id, _cMainTex);
            if (rk < 0)
                return false;
            if (rk == 0)
                return true;

            if (mgr.LoadTextureAsync(fileName, this, id, loadPriority))
                return true;
            _OnLoadFail(id);
        }
        return false;
    }

    public bool LoadMainTextureAsync(string fileName, MeshRenderer renderer, bool isMatInst = false, int loadPriority = 0) {
            if (renderer == null || string.IsNullOrEmpty(fileName))
                return false;

            var mgr = BaseResLoaderAsyncMgr.GetInstance();
            if (mgr != null) {
				ulong id;
				int rk = ReMake (fileName, renderer, BaseResLoaderAsyncType.MeshRenderMainTexture, isMatInst, out id, _cMainTex);
				if (rk < 0)
                    return false;
				if (rk == 0)
					return true;

                if (mgr.LoadTextureAsync(fileName, this, id, loadPriority))
                    return true;
                _OnLoadFail(id);
            }
            return false;
        }

		public bool LoadMaterialAsync(string fileName, SpriteRenderer renderer, int loadPriority = 0)
		{
			if (renderer == null || string.IsNullOrEmpty(fileName))
				return false;

			var mgr = BaseResLoaderAsyncMgr.GetInstance();
			if (mgr != null) {

				Material target;
				if (ExitsResKeyTag<Material> (renderer, fileName, out target)) {
					bool isSameLoading;
					RemoveSUBID(fileName, renderer.GetInstanceID(), BaseResLoaderAsyncType.SpriteRenderMaterial, out isSameLoading, true);
					if (renderer.sharedMaterial != target) {
						renderer.sharedMaterial = target;
						ClearInstanceMaterialMap (renderer);
					}
					return true;
				}

				ulong id;
				int rk = ReMake (fileName, renderer, BaseResLoaderAsyncType.SpriteRenderMaterial, false, out id, string.Empty, fileName);
				if (rk < 0)
					return false;
				if (rk == 0)
					return true;

				if (mgr.LoadMaterialAsync(fileName, this, id, loadPriority))
					return true;
				_OnLoadFail(id);
			}
			return false;
		}

		public bool LoadMaterialAsync(string fileName, MeshRenderer renderer, int loadPriority = 0)
		{
			if (renderer == null || string.IsNullOrEmpty(fileName))
				return false;

			var mgr = BaseResLoaderAsyncMgr.GetInstance();
			if (mgr != null) {

				Material target;
				if (ExitsResKeyTag<Material> (renderer, fileName, out target)) {
					bool isSameLoading;
					RemoveSUBID(fileName, renderer.GetInstanceID(), BaseResLoaderAsyncType.MeshRenderMaterial, out isSameLoading, true);
					if (renderer.sharedMaterial != target) {
						renderer.sharedMaterial = target;
						ClearInstanceMaterialMap (renderer);
					}
					return true;
				}

				ulong id;
				int rk = ReMake (fileName, renderer, BaseResLoaderAsyncType.MeshRenderMaterial, false, out id, string.Empty, fileName);
				if (rk < 0)
					return false;
				if (rk == 0)
					return true;

				if (mgr.LoadMaterialAsync(fileName, this, id, loadPriority))
					return true;
				_OnLoadFail(id);
			}
			return false;
		}

		public bool LoadMaterialAsync(string fileName, LineRenderer renderer, int loadPriority = 0)
		{
			if (renderer == null || string.IsNullOrEmpty(fileName))
				return false;

			var mgr = BaseResLoaderAsyncMgr.GetInstance();
			if (mgr != null) {

				Material target;
				if (ExitsResKeyTag<Material>(renderer, fileName, out target)) {
					bool isSameLoading;
					RemoveSUBID(fileName, renderer.GetInstanceID(), BaseResLoaderAsyncType.LineRenderMaterial, out isSameLoading, true);
					if (renderer.sharedMaterial != target) {
						renderer.sharedMaterial = target;
						ClearInstanceMaterialMap(renderer);
					}
					return true;
				}

				ulong id;
				int rk = ReMake(fileName, renderer, BaseResLoaderAsyncType.LineRenderMaterial, false, out id, string.Empty, fileName);
				if (rk < 0)
					return false;
				if (rk == 0)
					return true;

				if (mgr.LoadMaterialAsync(fileName, this, id, loadPriority))
					return true;
				_OnLoadFail(id);
			}
			return false;
		}

/*---------------------------------------------------- 异步加载回调 --------------------------------------------------------------*/

        protected virtual bool OnTextLoaded(TextAsset target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, bool isMatInst, string resName, string tag) {
        return false;
    }

        protected virtual bool OnTextureLoaded(Texture target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, bool isMatInst, string resName, string tag) {
            if (target != null && obj != null) {

                switch (asyncType) {
                    case BaseResLoaderAsyncType.SpriteRenderMainTexture: {
                            SpriteRenderer r1 = obj as SpriteRenderer;
                            var m1 = GetRealMaterial(r1, isMatInst);
                            if (m1 == null)
                                return false;
                            m1.mainTexture = target;
                            break;
                        }
                    case BaseResLoaderAsyncType.MeshRenderMainTexture:
                        MeshRenderer r2 = obj as MeshRenderer;
                        var m2 = GetRealMaterial(r2, isMatInst);
                        if (m2 == null)
                            return false;
                        m2.mainTexture = target;

                        break;
                case BaseResLoaderAsyncType.UIRawImageTexture:
                    UnityEngine.UI.RawImage r3 = obj as UnityEngine.UI.RawImage;
                    r3.texture = target;
                    break;
                    default:
                        return false;
                }

                SetResource<Texture>(obj, target, resName, tag);

                return true;
            }

            return false;
        }

		protected virtual bool OnShaderLoaded(Shader target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, bool isMatInst, string resName, string tag) {
                return false;
        }

		protected virtual bool OnPrefabLoaded(GameObject target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName, string tag)
		{
            if (!target || asyncType != BaseResLoaderAsyncType.PrefabAsset || !(obj is ICustomLoaderEvent receiver))
                return false;
            if (!receiver.OnLoaded(target, asyncType, resName, tag) || !this || !obj)
                return false;
            SetResource<GameObject>(obj, target, resName, tag);
            return true;
		}

		public bool _OnPrefabLoaded (GameObject target, ulong subID)
		{
			bool isMatInst;
			string resName, tag;
			UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
			if (obj != null) {
				if (!OnPrefabLoaded(target, obj, GetSubType(subID), resName, tag))
					return false;
			}
			return obj != null;
		}

        public bool _OnAudioClipLoaded(AudioClip target, ulong subID) {
            pendingPlayback.TryGetValue(subID, out var playback);
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
            var asyncType = GetSubType(subID);
            if (playback != null) {
                var source = playback.source;
                if (!this || !obj || !target || !source)
                    return false;
                SetResource<AudioClip>(obj, target, resName, tag);
                if (playback.oneShots != null) {
                    foreach (var shot in playback.oneShots) {
                        source.pitch = shot.y;
                        source.PlayOneShot(target, shot.x);
                    }
                } else {
                    source.clip = target;
                    source.loop = playback.loop;
                    source.volume = playback.volume;
                    source.pitch = playback.pitch;
                    if (playback.autoPlay)
                        source.Play();
                }
                return true;
            }
            if (!obj || !target || asyncType != BaseResLoaderAsyncType.AudioClipAsset || !(obj is ICustomLoaderEvent receiver))
                return false;
            if (!receiver.OnLoaded(target, asyncType, resName, tag) || !this || !obj)
                return false;
            SetResource<AudioClip>(obj, target, resName, tag);
            return true;
        }

        public bool _OnAnimationClipLoaded(AnimationClip target, ulong subID) {
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
            var asyncType = GetSubType(subID);
            if (!obj || !target || asyncType != BaseResLoaderAsyncType.AnimationClipAsset || !(obj is ICustomLoaderEvent receiver))
                return false;
            if (!receiver.OnLoaded(target, asyncType, resName, tag) || !this || !obj)
                return false;
            SetResource<AnimationClip>(obj, target, resName, tag);
            return true;
        }

        public bool _OnShaderLoaded(Shader target, ulong subID) {
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
            if (obj != null) {
				if (!OnShaderLoaded(target, obj, GetSubType(subID), isMatInst, resName, tag))
                    return false;
            }
            return obj != null;
        }

        public bool _OnTextureLoaded(Texture target, ulong subID) {
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
            if (obj != null) {

                if (!OnTextureLoaded(target, obj, GetSubType(subID), isMatInst, resName, tag))
                    return false;
            }
            return obj != null;
        }

        public bool _OnTextLoaded(TextAsset target, ulong subID) {
            bool isMatInst;
            string resName, tag;
        UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
        if (obj != null) {
            if (!OnTextLoaded(target, obj, GetSubType(subID), isMatInst, resName, tag))
                return false;
        }
        return obj != null;
    }

    protected virtual bool OnScriptObjectLoaded(ScriptableObject target, ICustomLoaderEvent obj, BaseResLoaderAsyncType asyncType, string resName, string tag) {
        if (target != null && obj != null) {
            switch (asyncType) {
                case BaseResLoaderAsyncType.ScriptObject: 
                    if (!obj.OnLoaded(target, asyncType, resName, tag))
                        return false;
                    break;
                default:
                    return false;

            }
            SetResource<ScriptableObject>(obj.CustomLoaderBehaviour, target, resName, tag);
            return true;
        }
        return false;
    }

        protected virtual bool OnAniControlLoaded(RuntimeAnimatorController target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName, string tag) {
            if (target != null && obj != null) {
                switch (asyncType) {
                    case BaseResLoaderAsyncType.AnimatorController:
                        Animator ani = obj as Animator;
                        ani.runtimeAnimatorController = target;
                        break;
                    default:
                        return false;

                }

                SetResource<RuntimeAnimatorController>(obj, target, resName, tag);
                return true;
            }

            return false;
        }

    protected virtual bool OnMainSceneLoaded(UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName, string tag) {
        if (obj != null) {
            switch (asyncType) {
                case BaseResLoaderAsyncType.LoadScene:
                        if (!string.IsNullOrEmpty(resName)) {
                            SetResource(obj.GetInstanceID(), this, typeof(UnityEngine.SceneManagement.Scene), resName, tag);
                            if (onSceneLoaded != null)
                                onSceneLoaded(resName, tag);
                            return true;
                        };
                    break;
            }
        }
        return false;
    }

    public System.Action<string, string> onSceneLoaded {
        get;
        set;
    }

        public bool _OnAniControlLoaded(RuntimeAnimatorController target, ulong subID) {
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);

            if (obj != null) {

                if (!OnAniControlLoaded(target, obj, GetSubType(subID), resName, tag))
                    return false;
            }
            return obj != null;
        }

    public bool _OnScriptObjectLoaded(ScriptableObject target, ulong subID) {
        bool isMatInst;
        string resName, tag;
        UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
        if (obj != null) {
            if (!OnScriptObjectLoaded(target, obj as ICustomLoaderEvent, GetSubType(subID), resName, tag))
                return false;
        }
        return obj != null;
    }

    public bool _OnMainSceneLoaded(ulong subID) {
        bool isMatInst;
        string resName, tag;
        UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
        if (obj != null) {
            if (!OnMainSceneLoaded(obj, GetSubType(subID), resName, tag))
                return false;
        }

        return obj != null;
    }


        protected virtual bool OnMaterialLoaded(Material target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName, string tag)
		{
			if (target != null && obj != null) {
				switch (asyncType) {
				case BaseResLoaderAsyncType.MeshRenderMaterial:
					MeshRenderer o1 = obj as MeshRenderer;
					o1.sharedMaterial = target;
					ClearInstanceMaterialMap (o1);
					break;
				case BaseResLoaderAsyncType.SpriteRenderMaterial:
					SpriteRenderer o2 = obj as SpriteRenderer;
					o2.sharedMaterial = target;
					ClearInstanceMaterialMap (o2);
					break;
				case BaseResLoaderAsyncType.LineRenderMaterial:
					LineRenderer o3 = obj as LineRenderer;
					o3.sharedMaterial = target;
					ClearInstanceMaterialMap (o3);
					break;
				default:
					return false;

				}

				SetResources(target, null, typeof(Material[]));
				SetResource<Material>(obj, target, resName, tag);
				return true;
			}

			return false;
		}

		public bool _OnMaterialLoaded (Material target, ulong subID)
		{
			bool isMatInst;
			string resName, tag;
			UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);

			if (obj != null) {

				if (!OnMaterialLoaded(target, obj, GetSubType(subID), resName, tag))
					return false;
			}
			return obj != null;
		}

        protected virtual bool OnFontLoaded(Font target, UnityEngine.Object obj, BaseResLoaderAsyncType asyncType, string resName, string tag) {
            if (target != null && obj != null) {
                switch (asyncType) {
                    case BaseResLoaderAsyncType.TextMeshFont:
                        TextMesh text = obj as TextMesh;
                        text.font = target;
                        break;
                case BaseResLoaderAsyncType.UITextFont:
                    UnityEngine.UI.Text text1 = obj as UnityEngine.UI.Text;
                    text1.font = target;
                    break;
                    default:
                        return false;

                }

                SetResource<Font>(obj, target, resName, tag);
                return true;
            }

            return false;
        }

        public bool _OnFontLoaded(Font target, ulong subID) {
            bool isMatInst;
            string resName, tag;
            UnityEngine.Object obj = RemoveSubID(subID, out isMatInst, out resName, out tag);
            if (obj != null) {
                if (!OnFontLoaded(target, obj, GetSubType(subID), resName, tag))
                    return false;
            }
            return obj != null;
        }
    }

//}
