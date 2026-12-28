using System;
using System.Runtime.InteropServices;

public class Pad
{
    [DllImport("winmm.dll")]
    public static extern int joyGetPosEx(int id, [In, Out] int[] data);
    [DllImport("winmm.dll")]
    public static extern int joyGetDevCapsW(IntPtr id, [Out] byte[] data, int len);
    public static int Find()
    {
        for (int i = 0; i < 16; i++)
        {
            byte[] b = new byte[728];
            if (joyGetDevCapsW((IntPtr)i, b, b.Length) == 0 && BitConverter.ToInt32(b, 0) == 0x10810)
                return i;
        }

        return -1;
    }
}
