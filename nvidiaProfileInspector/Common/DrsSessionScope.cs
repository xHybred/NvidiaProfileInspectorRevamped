using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using nvw = nvidiaProfileInspector.Native.NVAPI2.NvapiDrsWrapper;

namespace nvidiaProfileInspector.Common
{
    public static class DrsSessionScope
    {
        private static readonly object _sync = new object();
        private static IntPtr _globalSession;
        private static volatile List<IntPtr> _profileHandles;

        public static T DrsSession<T>(Func<IntPtr, T> action)
        {
            return action(GetGlobalSession());
        }

        public static void EmptyDrsSession(Action<IntPtr> action)
        {
            lock (_sync)
            {
                var hSession = CreateSession();
                try
                {
                    action(hSession);
                }
                finally
                {
                    var nvRes = nvw.Instance.DRS_DestroySession(hSession);
                    if (nvRes != NvAPI_Status.NVAPI_OK)
                        throw new NvapiException("DRS_DestroySession", nvRes);
                }
            }
        }

        public static void DestroyGlobalSession()
        {
            lock (_sync)
            {
                if (_globalSession == IntPtr.Zero)
                    return;

                nvw.Instance.DRS_DestroySession(_globalSession);
                _globalSession = IntPtr.Zero;
                _profileHandles = null;
            }
        }

        /// <summary>Held while the profiles are listed, so a second caller gets the finished list.</summary>
        internal static readonly object ProfileHandlesLock = new object();

        // Enumerating thousands of profiles gets slower with every index, so the shared session keeps the list.
        internal static List<IntPtr> GetProfileHandles(IntPtr hSession)
        {
            return hSession == _globalSession ? _profileHandles : null;
        }

        internal static void SetProfileHandles(IntPtr hSession, List<IntPtr> profileHandles)
        {
            if (hSession == _globalSession)
                _profileHandles = profileHandles;
        }

        private static IntPtr GetGlobalSession()
        {
            lock (_sync)
            {
                if (_globalSession == IntPtr.Zero)
                {
                    var hSession = CreateSession();
                    var nvRes = nvw.Instance.DRS_LoadSettings(hSession);
                    if (nvRes != NvAPI_Status.NVAPI_OK)
                    {
                        nvw.Instance.DRS_DestroySession(hSession);
                        throw new NvapiException("DRS_LoadSettings", nvRes);
                    }
                    _globalSession = hSession;
                }

                return _globalSession;
            }
        }

        private static IntPtr CreateSession()
        {
            var hSession = IntPtr.Zero;
            var nvRes = nvw.Instance.DRS_CreateSession(ref hSession);
            if (nvRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_CreateSession", nvRes);
            return hSession;
        }
    }
}
