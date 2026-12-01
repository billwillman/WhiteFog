using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Utils;

namespace NsLib.ResMgr {

     public interface IBaseResLoaderAsyncListener {
        int UUID {
            get;
        }

        bool _OnShaderLoaded(Shader target, ulong subID);
		bool _OnTextureLoaded(Texture target, ulong subID);
        bool _OnAniControlLoaded(RuntimeAnimatorController target, ulong subID);
        bool _OnMainSceneLoaded(ulong subID);
        bool _OnFontLoaded(Font target, ulong subID);
        bool _OnTextLoaded(TextAsset target, ulong subID);
		bool _OnMaterialLoaded (Material target, ulong subID);
		bool _OnPrefabLoaded (GameObject target, ulong subID);
        bool _OnAudioClipLoaded(AudioClip clip, ulong subID);
        bool _OnScriptObjectLoaded(ScriptableObject target, ulong subID);


        void _OnLoadFail (ulong subID);
    }


    public class ListenerLoaderNode: NoLockPoolNode<ListenerLoaderNode> {
        internal List<Action<UnityEngine.Object>> AssetCallbacks;
        
		public ulong SubID {
            get;
            protected set;
        }

        public bool isMatInst {
            get;
            protected set;
        }

        public UnityEngine.Object obj {
            get;
            protected set;
        }

		public string fileName {
			get;
			protected set;
		}

		public string resName {
			get;
			protected set;
		}

		public string tag {
			get;
			protected set;
		}

		public static ListenerLoaderNode CreateNode (string fileName, ulong id, UnityEngine.Object obj, bool isMatInst = false, string resName = "", string tag = "") {
            ListenerLoaderNode ret = AbstractNoLockPool<ListenerLoaderNode>.GetNode() as ListenerLoaderNode;
            ret.SubID = id;
            ret.obj = obj;
            ret.isMatInst = isMatInst;
			ret.resName = resName;
			ret.tag = tag;
			ret.fileName = fileName;
            return ret;
        }

        protected override void OnFree() {
            AssetCallbacks?.Clear();
            AssetCallbacks = null;
            SubID = 0;
            obj = null;
			isMatInst = false;
			resName = string.Empty;
			tag = string.Empty;
			fileName = string.Empty;
        }
    }
    

	public class BaseResLoaderAsyncMgr : Singleton<BaseResLoaderAsyncMgr> {
        private Dictionary<int, IBaseResLoaderAsyncListener> m_ListernMap = new Dictionary<int, IBaseResLoaderAsyncListener>();

        public bool RegListener(IBaseResLoaderAsyncListener listener) {
            if (listener == null)
                return false;
            m_ListernMap[listener.UUID] = listener;
            return true;
        }

        public void RemoveListener(IBaseResLoaderAsyncListener listener) {
            if (listener == null)
                return;
            var uuid = listener.UUID;
            if (m_ListernMap.ContainsKey(uuid))
                m_ListernMap.Remove(uuid);
        }

		public bool LoadMaterialAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0)
		{
			if (listener == null || string.IsNullOrEmpty(fileName))
				return false;
			int uuid = listener.UUID;
			listener = null;

			return ResourceMgr.Instance.LoadMaterialAsync (fileName,
				(float process, bool isDone, Material target) => {
					if (isDone) {
						if (target != null) {
							IBaseResLoaderAsyncListener listen;

							if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
								if (!listen._OnMaterialLoaded(target, subID))
									ResourceMgr.Instance.DestroyObject(target);
							} else {
								ResourceMgr.Instance.DestroyObject(target);
							}
						} else {
							IBaseResLoaderAsyncListener listen;
							if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
								listen._OnLoadFail(subID);
						}
					}
				},
				ResourceCacheType.rctRefAdd, loadPriority
			);
		}

        public bool LoadPrefabAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            return LoadPrefabAsync(fileName, listener, subID, loadPriority, null);
        }

        internal bool LoadPrefabAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority, ListenerLoaderNode request) {
            if (listener == null || string.IsNullOrEmpty(fileName)) return false;
            return ResourceMgr.Instance.LoadPrefabAsync(fileName,
                AssetResult<GameObject>(listener.UUID, subID, request, (owner, prefab, id) => owner._OnPrefabLoaded(prefab, id)),
                ResourceCacheType.rctRefAdd, loadPriority);
        }

        public bool LoadAudioClipAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            return LoadAudioClipAsync(fileName, listener, subID, loadPriority, null);
        }

        internal bool LoadAudioClipAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority, ListenerLoaderNode request) {
            if (listener == null || string.IsNullOrEmpty(fileName)) return false;
            return ResourceMgr.Instance.LoadAudioClipAsync(fileName,
                AssetResult<AudioClip>(listener.UUID, subID, request, (owner, clip, id) => owner._OnAudioClipLoaded(clip, id)),
                ResourceCacheType.rctRefAdd, loadPriority);
        }

        private Action<float, bool, T> AssetResult<T>(int uuid, ulong subID, ListenerLoaderNode request,
            Func<IBaseResLoaderAsyncListener, T, ulong, bool> notify) where T : UnityEngine.Object {
            var callbacks = request?.AssetCallbacks;
            return (_, done, asset) => {
                if (!done) return;
                if (request?.AssetCallbacks == callbacks && m_ListernMap.TryGetValue(uuid, out var owner)) {
                    if (!asset && request == null) {
                        owner._OnLoadFail(subID);
                        return;
                    }
                    if (notify(owner, asset, subID)) return;
                }
                if (asset) ResourceMgr.Instance.DestroyObject(asset);
            };
        }

        public bool LoadTextAssetAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;
            int uuid = listener.UUID;
            listener = null;

            return ResourceMgr.Instance.LoadTextAsync(fileName,
                    (float process, bool isDone, TextAsset target) =>
                    {
                        if (isDone) {
                            if (target != null) {
                                IBaseResLoaderAsyncListener listen;

                                if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                                    if (!listen._OnTextLoaded(target, subID))
                                        ResourceMgr.Instance.DestroyObject(target);
                                } else {
                                    ResourceMgr.Instance.DestroyObject(target);
                                }
                            } else {
                                IBaseResLoaderAsyncListener listen;
                                if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
                                    listen._OnLoadFail(subID);
                            }
                        }
                    }
                );
        }

        public bool LoadFontAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;
            int uuid = listener.UUID;
            listener = null;

            return ResourceMgr.Instance.LoadFontAsync(fileName,
                (float process, bool isDone, Font target) =>
                {
                    if (isDone) {
                        if (target != null) {
                            IBaseResLoaderAsyncListener listen;

                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                                if (!listen._OnFontLoaded(target, subID))
                                    ResourceMgr.Instance.DestroyObject(target);
                            } else {
                                ResourceMgr.Instance.DestroyObject(target);
                            }
                        } else {
                            IBaseResLoaderAsyncListener listen;
                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
								listen._OnLoadFail(subID);
                        }
                    }
                },
                ResourceCacheType.rctRefAdd, loadPriority
                );
        }

        public bool LoadMainSceneABAsync(string sceneName, IBaseResLoaderAsyncListener listener, ulong subID, bool isInternAB = true, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(sceneName))
                return false;
            int uuid = listener.UUID;
            listener = null;

            if (isInternAB)
                return ResourceMgr.Instance.InteralLoadSceneAsync(sceneName, () =>
                {
                    IBaseResLoaderAsyncListener listen;
                    if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                        if (!listen._OnMainSceneLoaded(subID))
                            ResourceMgr.Instance.InteralCloseScene(sceneName);

                    } else {
                        ResourceMgr.Instance.InteralCloseScene(sceneName);
                    }
                }, loadPriority);
            else
                return ResourceMgr.Instance.LoadSceneAsync(sceneName, false, (AsyncOperation opt, bool isDone) =>
                    {
                        if (isDone) {
                            IBaseResLoaderAsyncListener listen;
                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                                if (!listen._OnMainSceneLoaded(subID))
                                    ResourceMgr.Instance.CloseScene(sceneName);

                            } else {
                                ResourceMgr.Instance.CloseScene(sceneName);
                            }
                        }
            }, true, loadPriority);
        }

        public bool LoadScriptObjectAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;
            int uuid = listener.UUID;
            listener = null;
            return ResourceMgr.Instance.LoadScriptableObjectAsync(fileName, ResourceCacheType.rctRefAdd, (float process, bool isDone, ScriptableObject target) =>
            {
                if (isDone) {
                    if (target != null) {
                        IBaseResLoaderAsyncListener listen;

                        if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                            if (!listen._OnScriptObjectLoaded(target, subID))
                                ResourceMgr.Instance.DestroyObject(target);
                        } else {
                            ResourceMgr.Instance.DestroyObject(target);
                        }
                    } else {
                        IBaseResLoaderAsyncListener listen;
                        if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
                            listen._OnLoadFail(subID);
                    }
                }
            });
        }

        public bool LoadAniControllerAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;
            int uuid = listener.UUID;
            listener = null;

            return ResourceMgr.Instance.LoadAniControllerAsync(fileName,
                (float process, bool isDone, RuntimeAnimatorController target) =>
                {
                    if (isDone) {
                        if (target != null) {
                            IBaseResLoaderAsyncListener listen;

                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                                if (!listen._OnAniControlLoaded(target, subID))
                                    ResourceMgr.Instance.DestroyObject(target);
                            } else {
                                ResourceMgr.Instance.DestroyObject(target);
                            }
                        } else {
                            IBaseResLoaderAsyncListener listen;
                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
								listen._OnLoadFail(subID);
                        }
                    }
                },
                ResourceCacheType.rctRefAdd, loadPriority);
        }

        public bool LoadShaderAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;

            int uuid = listener.UUID;
            listener = null;

            return ResourceMgr.Instance.LoadShaderAsync(fileName,
                (float process, bool isDone, Shader target) =>
                {
                    if (isDone) {
                        if (target != null) {
                            IBaseResLoaderAsyncListener listen;

                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                                if (!listen._OnShaderLoaded(target, subID))
                                    ResourceMgr.Instance.DestroyObject(target);
                            } else {
                                ResourceMgr.Instance.DestroyObject(target);
                            }
                        } else {
                            IBaseResLoaderAsyncListener listen;
                            if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
								listen._OnLoadFail(subID);
                        }
                    }
                }
                , ResourceCacheType.rctRefAdd, loadPriority);
        }


        public bool LoadTextureAsync(string fileName, IBaseResLoaderAsyncListener listener, ulong subID, int loadPriority = 0) {
            if (listener == null || string.IsNullOrEmpty(fileName))
                return false;

            int uuid = listener.UUID;
            listener = null;

            return ResourceMgr.Instance.LoadTextureAsync(fileName, 
                (float process, bool isDone, Texture target)=>
                {
                    if (isDone) {
						if (target != null)
						{
							IBaseResLoaderAsyncListener listen;

							if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null) {
                            	if (!listen._OnTextureLoaded(target, subID))
                                	ResourceMgr.Instance.DestroyObject(target);
                        	} else {
                            	ResourceMgr.Instance.DestroyObject(target);
                        	}
						} else
						{
							IBaseResLoaderAsyncListener listen;
							if (m_ListernMap.TryGetValue(uuid, out listen) && listen != null)
								listen._OnLoadFail(subID);
						}
					}
                }
                , ResourceCacheType.rctRefAdd, loadPriority);
        }
    }
}
