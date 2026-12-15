using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Transactions;
using YDotNet.Document.Types.Branches;
using YDotNet.Document.Types.XmlElements;
using YDotNet.Infrastructure;

namespace CoWork.Server;

/// <summary>
/// An XML element's attributes as Yjs keeps them: any JSON value, not only a string. YDotNet 0.7.0 reads and writes them as strings only, and
/// y-prosemirror writes ProseMirror's attributes as they are (a heading's level is the number 2, a list's tight is a boolean), so a string
/// would open in the browser as a different document ("2" orders a list from "20"). This calls Yjs's own functions for one attribute, with a
/// typed value, on YDotNet's handles. Pinned to YDotNet 0.7.0 (the layout of yffi's YInput); the document tests fail if that changes.
/// </summary>
static class YjsAttributes
{
    // yffi's YInput: { int8 tag; uint32 len; union { flag, double, int64, char*, … } } (24 bytes, the union is 16)
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct YInput
    {
        [FieldOffset(0)] public sbyte Tag;
        [FieldOffset(4)] public uint Len;
        [FieldOffset(8)] public byte Flag;
        [FieldOffset(8)] public double Num;
        [FieldOffset(8)] public nint Str;
    }

    const sbyte Bool = -8, Num = -7, Str = -5, Null = -1;

    [DllImport("yrs", EntryPoint = "yxmlelem_insert_attr")]
    static extern void InsertAttr(nint xml, nint txn, nint name, ref YInput value);

    [DllImport("yrs", EntryPoint = "yxmlelem_get_attr")]
    static extern nint GetAttr(nint xml, nint txn, nint name);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetHandle")]
    static extern nint BranchHandle(Branch branch, Transaction transaction);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Handle")]
    static extern nint Handle(UnmanagedResource resource);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "CreateAndRelease")]
    static extern Output? OutputOf(Output? _, nint handle, Doc doc);

    /// <summary>Sets an attribute to a string, a number, a boolean or null.</summary>
    public static void Set(XmlElement element, Transaction tx, string name, object? value)
    {
        var n = Marshal.StringToCoTaskMemUTF8(name);
        var s = value is string text ? Marshal.StringToCoTaskMemUTF8(text) : 0;
        try
        {
            var input = value switch
            {
                null => new YInput { Tag = Null },
                bool b => new YInput { Tag = Bool, Len = 1, Flag = (byte)(b ? 1 : 0) },
                string => new YInput { Tag = Str, Len = 1, Str = s },
                _ => new YInput { Tag = Num, Len = 1, Num = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) },
            };
            InsertAttr(BranchHandle(element, tx), Handle(tx), n, ref input);
        }
        finally
        {
            Marshal.FreeCoTaskMem(n);
            if (s != 0) Marshal.FreeCoTaskMem(s);
        }
    }

    /// <summary>An attribute as a string, a long (a whole number), a double, a boolean, or null when it isn't there (or is null).</summary>
    public static object? Get(Doc doc, XmlElement element, Transaction tx, string name)
    {
        var n = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            var handle = GetAttr(BranchHandle(element, tx), Handle(tx), n);
            if (handle == 0) return null;
            var o = OutputOf(null, handle, doc);
            return o?.Tag switch
            {
                OutputTag.String => o.String,
                OutputTag.Boolean => o.Boolean,
                OutputTag.Long => o.Long,
                OutputTag.Double => o.Double is var d && d == Math.Floor(d) && Math.Abs(d) < 1e15 ? (long)d : o.Double,
                _ => null,
            };
        }
        finally { Marshal.FreeCoTaskMem(n); }
    }
}
