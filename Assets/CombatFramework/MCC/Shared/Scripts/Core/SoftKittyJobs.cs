using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty
{
    [System.Serializable]
    public class Arg
    {
        public string uid;
        public object mValue;
        public Arg(string _uid, object _value)
        {
            uid = _uid;
            mValue = _value;
        }
    }

    public delegate void JobCallback(ref SoftKittyJob _job);



    [System.Serializable]
    public class SoftKittyJob
    {
        public string uid;
        public int _skip = 0;
        public JobCallback callBack;
        public List<Arg> args = new List<Arg>();
        private Dictionary<string, Arg> argDic = new Dictionary<string, Arg>();
        private bool inited = false;

        public SoftKittyJob(string _uid, JobCallback _target, params Arg[] _args)
        {
            uid = _uid;
            _skip = 0;
            callBack = _target;
            args.AddRange(_args);
        }

        public object GetArg(string _uid)
        {
            if (!inited)
            {
                argDic.Clear();
                foreach (var obj in args)
                {
                    argDic.Add(obj.uid, obj);
                }
                inited = true;
            }
            return argDic[_uid].mValue;
        }

        public void SetArg(string _uid, int _value)
        {
            if (!inited)
            {
                argDic.Clear();
                foreach (var obj in args)
                {
                    argDic.Add(obj.uid, obj);
                }
                inited = true;
            }
             argDic[_uid].mValue= _value;
        }

        public void Skip(int _frame)
        {
            _skip = _frame;
        }

    }

    public class SoftKittyJobObj : MonoBehaviour
    {
        public SoftKittyJob mJob;

        internal string RegisteredUid { get; set; }

        private void Update()
        {
            if (mJob == null || mJob.callBack == null)
            {
                SoftKittyJobs.Unregister(this);
                mJob = null;
                Destroy(gameObject);
                return;
            }
            if (mJob._skip > 0)
                mJob._skip--;
            else
                mJob.callBack(ref mJob);
        }

        private void OnDestroy()
        {
            SoftKittyJobs.Unregister(this);
            mJob = null;
        }
    }


    public class SoftKittyJobs
    {
        public static Dictionary<string, SoftKittyJobObj> jobDic = new Dictionary<string, SoftKittyJobObj>();

        public static bool isJobExist(string _uid)
        {
            return jobDic.TryGetValue(_uid, out var runner) && runner;
        }

        public static void StartJob(string _uid, JobCallback _callback, params Arg[] _args)
        {
            var job = new SoftKittyJob(_uid, _callback, _args);
            if (!jobDic.TryGetValue(_uid, out var runner) || !runner)
            {
                runner = new GameObject("SoftKittyJob_" + _uid).AddComponent<SoftKittyJobObj>();
                runner.RegisteredUid = _uid;
                jobDic[_uid] = runner;
            }
            runner.mJob = job;
        }

        internal static void Unregister(SoftKittyJobObj runner)
        {
            var uid = runner.RegisteredUid;
            if (uid != null && jobDic.TryGetValue(uid, out var current) && ReferenceEquals(current, runner))
                jobDic.Remove(uid);
            runner.RegisteredUid = null;
        }

        public static bool EndJob(string _uid)
        {
            if (!jobDic.TryGetValue(_uid, out var runner))
                return false;
            jobDic.Remove(_uid);
            if (runner)
            {
                runner.RegisteredUid = null;
                runner.mJob = null;
                GameObject.Destroy(runner.gameObject);
            }
            return true;
        }

    }
}
