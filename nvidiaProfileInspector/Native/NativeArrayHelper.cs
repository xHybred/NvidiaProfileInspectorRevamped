using System;
using System.Runtime.InteropServices;

namespace nvidiaProfileInspector.Native
{
    public static class NativeArrayHelper
    {
        private const uint LMEM_ZEROINIT = 0x40;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalAlloc(uint flags, UIntPtr byteCount);

        /// <summary>Release the memory with <see cref="Marshal.FreeHGlobal"/>.</summary>
        public static IntPtr AllocZeroed(int byteCount)
        {
            var pointer = LocalAlloc(LMEM_ZEROINIT, (UIntPtr)(uint)byteCount);
            if (pointer == IntPtr.Zero)
                throw new OutOfMemoryException();
            return pointer;
        }

        public static T[] GetArrayData<T>(IntPtr sourcePointer, int itemCount) where T : struct
        {
            var result = new T[itemCount];
            var sizeOfItem = Marshal.SizeOf(typeof(T));
            for (int i = 0; i < itemCount; i++)
                result[i] = (T)Marshal.PtrToStructure(sourcePointer + (sizeOfItem * i), typeof(T));
            return result;
        }
    }
}
