// 从 PE 文件里完整导出图标组（RT_GROUP_ICON + 全部 RT_ICON），重组成标准 .ico。
// 比 Icon.ExtractAssociatedIcon 强的地方：能拿到 256x256（含 PNG 压缩条目）等全部尺寸。
// 编译：csc /target:exe /out:IconExtract.exe IconExtract.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

internal static class IconExtract
{
    const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
    const int RT_ICON = 3;
    const int RT_GROUP_ICON = 14;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool FreeLibrary(IntPtr module);

    delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumResNameProc callback, IntPtr param);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr LoadResource(IntPtr module, IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr LockResource(IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint SizeofResource(IntPtr module, IntPtr handle);

    static IntPtr RT(int id) { return new IntPtr(id); }

    static byte[] ReadResource(IntPtr module, IntPtr name, int type)
    {
        IntPtr h = FindResource(module, name, RT(type));
        if (h == IntPtr.Zero) return null;
        uint size = SizeofResource(module, h);
        IntPtr loaded = LoadResource(module, h);
        IntPtr data = LockResource(loaded);
        if (data == IntPtr.Zero || size == 0) return null;
        byte[] buf = new byte[size];
        Marshal.Copy(data, buf, 0, (int)size);
        return buf;
    }

    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("用法: IconExtract.exe <源exe> <输出.ico> [组序号，默认0]");
            return 2;
        }
        string src = args[0], dst = args[1];
        int groupIndex = args.Length > 2 ? int.Parse(args[2]) : 0;

        IntPtr module = LoadLibraryEx(src, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
        if (module == IntPtr.Zero)
        {
            Console.WriteLine("LoadLibraryEx 失败: " + Marshal.GetLastWin32Error());
            return 3;
        }

        var groups = new List<IntPtr>();
        EnumResourceNames(module, RT(RT_GROUP_ICON), delegate(IntPtr m, IntPtr type, IntPtr name, IntPtr p)
        {
            groups.Add(name);
            return true;
        }, IntPtr.Zero);

        Console.WriteLine("图标组数量: " + groups.Count);
        if (groups.Count == 0 || groupIndex >= groups.Count) { return 4; }

        byte[] grp = ReadResource(module, groups[groupIndex], RT_GROUP_ICON);
        if (grp == null) { Console.WriteLine("读不到图标组"); return 5; }

        // GRPICONDIR: reserved(2) type(2) count(2) 之后是 count 个 GRPICONDIRENTRY(14 字节)
        int count = BitConverter.ToUInt16(grp, 4);
        Console.WriteLine("组内图片数: " + count);

        var entries = new List<byte[]>();   // 图像数据
        var metas = new List<byte[]>();     // 每个 16 字节的 ICONDIRENTRY（先占位，稍后填偏移）
        int offset = 6 + 16 * count;

        for (int i = 0; i < count; i++)
        {
            int p = 6 + 14 * i;
            byte w = grp[p + 0];
            byte h = grp[p + 1];
            byte colors = grp[p + 2];
            byte reserved = grp[p + 3];
            ushort planes = BitConverter.ToUInt16(grp, p + 4);
            ushort bitCount = BitConverter.ToUInt16(grp, p + 6);
            uint bytesInRes = BitConverter.ToUInt32(grp, p + 8);
            ushort id = BitConverter.ToUInt16(grp, p + 12);

            byte[] img = ReadResource(module, new IntPtr(id), RT_ICON);
            if (img == null)
            {
                Console.WriteLine("  跳过缺失的 RT_ICON id=" + id);
                continue;
            }

            var meta = new byte[16];
            meta[0] = w; meta[1] = h; meta[2] = colors; meta[3] = reserved;
            Array.Copy(BitConverter.GetBytes(planes), 0, meta, 4, 2);
            Array.Copy(BitConverter.GetBytes(bitCount), 0, meta, 6, 2);
            Array.Copy(BitConverter.GetBytes(bytesInRes), 0, meta, 8, 4);
            Array.Copy(BitConverter.GetBytes(offset), 0, meta, 12, 4);

            metas.Add(meta);
            entries.Add(img);
            offset += img.Length;

            int dispSize = w == 0 ? 256 : w;
            Console.WriteLine("  " + dispSize + "x" + (h == 0 ? 256 : h) +
                              "  " + bitCount + "bpp  " + bytesInRes + " 字节" +
                              (img.Length > 8 && img[0] == 0x89 && img[1] == 0x50 ? "  [PNG]" : ""));
        }

        using (var fs = new FileStream(dst, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);            // reserved
            bw.Write((ushort)1);            // type = icon
            bw.Write((ushort)metas.Count);
            foreach (var m in metas) bw.Write(m);
            foreach (var e in entries) bw.Write(e);
        }

        FreeLibrary(module);
        Console.WriteLine("已写出 " + dst + " (" + new FileInfo(dst).Length + " 字节)");
        return 0;
    }
}
