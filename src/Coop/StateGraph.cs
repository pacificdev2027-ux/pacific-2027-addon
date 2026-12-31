using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

namespace Pacific2027.Coop;

/// <summary>
/// A picture of the whole campaign: every object that can be reached from the roots, numbered in the order it is found, with its contents.
/// Two PCs that hold the same campaign number it alike, so a change made on one can be named by number and put into the other.
/// </summary>
internal sealed class StateGraph
{
    private sealed class ByReference : IEqualityComparer<object>
    {
        bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
        int IEqualityComparer<object>.GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }

    internal readonly List<object> Objects;
    private readonly Dictionary<object, int> _ids;
    private long[] _nums; private int _n;
    private object[] _refs; private int _r;
    private int[] _numAt, _refAt;

    private StateGraph(int objects, int nums, int refs)
    {
        Objects = new List<object>(objects); _ids = new Dictionary<object, int>(objects, new ByReference());
        _nums = new long[Math.Max(64, nums)]; _refs = new object[Math.Max(64, refs)];
        _numAt = new int[objects + 2]; _refAt = new int[objects + 2];
    }

    /// <param name="like">An earlier picture of the same campaign, only to know how much room is needed.</param>
    internal static StateGraph Take(StateGraph like, params object[] roots)
    {
        var g = like == null ? new StateGraph(1024, 4096, 4096) : new StateGraph(like.Objects.Count + 256, like._n + 4096, like._r + 4096);
        foreach (var r in roots) g.Ref(r);
        g._n = g._r = 0;
        for (int i = 0; i < g.Objects.Count; i++)
        {
            if (i + 1 >= g._numAt.Length) { Array.Resize(ref g._numAt, g._numAt.Length * 2); Array.Resize(ref g._refAt, g._refAt.Length * 2); }
            g._numAt[i] = g._n; g._refAt[i] = g._r;
            var o = g.Objects[i];
            Shape.Of(o.GetType()).Read(o, g);
            g._numAt[i + 1] = g._n; g._refAt[i + 1] = g._r;
        }
        return g;
    }

    internal void Num(long v) { if (_n == _nums.Length) Array.Resize(ref _nums, _n * 2); _nums[_n++] = v; }

    internal void Ref(object o)
    {
        if (_r == _refs.Length) Array.Resize(ref _refs, _r * 2);
        _refs[_r++] = o;
        if (o == null || o is string || FieldRules.Plain(o.GetType()) || _ids == null || _ids.ContainsKey(o)) return;
        _ids.Add(o, Objects.Count); Objects.Add(o);
    }

    private static bool Same(object a, object b) => ReferenceEquals(a, b) || (a != null && b != null && (a is string || a is ValueType) && a.Equals(b));

    private static bool Same(StateGraph a, int i, StateGraph b, int j)
    {
        int n = a._numAt[i + 1] - a._numAt[i], r = a._refAt[i + 1] - a._refAt[i];
        if (n != b._numAt[j + 1] - b._numAt[j] || r != b._refAt[j + 1] - b._refAt[j]) return false;
        int p = a._numAt[i], q = b._numAt[j];
        for (int k = 0; k < n; k++) if (a._nums[p + k] != b._nums[q + k]) return false;
        p = a._refAt[i]; q = b._refAt[j];
        for (int k = 0; k < r; k++) if (!Same(a._refs[p + k], b._refs[q + k])) return false;
        return true;
    }

    private Cursor At(int i) => new Cursor { Nums = _nums, N = _numAt[i], Refs = _refs, R = _refAt[i] };

    /// <summary>A number for the whole contents: equal on both PCs as long as the two campaigns are equal.</summary>
    internal ulong Check()
    {
        ulong h = 14695981039346656037;
        void Mix(ulong v) { h = (h ^ v) * 1099511628211; h ^= h >> 29; }
        for (int i = 0; i < _n; i++) Mix((ulong)_nums[i]);
        for (int i = 0; i < _r; i++)
        {
            var o = _refs[i];
            if (o == null) Mix(1);
            else if (o is string s) { ulong k = 7; foreach (char c in s) k = k * 31 + c; Mix(k); }
            else if (_ids.TryGetValue(o, out int id)) Mix((ulong)id + 1000);
            else Mix((ulong)o.ToString().Length);
        }
        return h;
    }

    // ---------------- changes ----------------

    /// <summary>What turned this picture into the later one, or null when nothing did. Also puts the campaign it was taken from in the same inner order as the other PC's will have.</summary>
    internal byte[] ChangesTo(StateGraph now, List<string> what = null)
    {
        var fresh = new List<int>(); var changed = new List<(int Id, int Now)>();
        var number = new int[now.Objects.Count];
        for (int j = 0; j < now.Objects.Count; j++)
        {
            if (_ids.TryGetValue(now.Objects[j], out int i)) { number[j] = i; if (!Same(this, i, now, j)) changed.Add((i, j)); }
            else { number[j] = Objects.Count + fresh.Count; fresh.Add(j); }
        }
        if (changed.Count == 0) return null;
        if (what != null) foreach (var (i, j) in changed) what.Add(Describe(i, now, j));
        var raw = new MemoryStream();
        using (var w = new BinaryWriter(raw, Encoding.UTF8, true))
        {
            var strings = new Dictionary<string, int>();
            void Text(string s)
            {
                if (strings.TryGetValue(s, out int k)) { Var(w, (ulong)k + 1); return; }
                Var(w, 0); w.Write(s); strings[s] = strings.Count;
            }
            Var(w, (ulong)Objects.Count); Var(w, (ulong)fresh.Count);
            foreach (int j in fresh) { var o = now.Objects[j]; Text(TypeName(o.GetType())); Var(w, (ulong)Shape.Of(o.GetType()).Extra(o)); }
            Var(w, (ulong)changed.Count);
            foreach (var (i, _) in changed) Var(w, (ulong)i);
            void Contents(int j)
            {
                Var(w, (ulong)(now._numAt[j + 1] - now._numAt[j])); Var(w, (ulong)(now._refAt[j + 1] - now._refAt[j]));
                for (int k = now._numAt[j]; k < now._numAt[j + 1]; k++) { long v = now._nums[k]; Var(w, (ulong)((v << 1) ^ (v >> 63))); }
                for (int k = now._refAt[j]; k < now._refAt[j + 1]; k++)
                {
                    var o = now._refs[k];
                    if (o == null) w.Write((byte)0);
                    else if (o is string s) { w.Write((byte)1); Text(s); }
                    else if (now._ids.TryGetValue(o, out int id)) { w.Write((byte)2); Var(w, (ulong)number[id]); }
                    else Boxed(w, o);
                }
            }
            foreach (int j in fresh) Contents(j);
            foreach (var (_, j) in changed) Contents(j);
        }
        foreach (int j in fresh) now.Refill(j);
        foreach (var (_, j) in changed) now.Refill(j);
        var packed = new MemoryStream();
        using (var z = new DeflateStream(packed, CompressionLevel.Fastest, true)) { raw.Position = 0; raw.CopyTo(z); }
        return packed.ToArray();
    }

    /// <summary>
    /// Closes the gaps that removed entries left in maps and sets. A new entry goes into a gap, so where it comes in the order depends on them;
    /// an order that was refused has closed them on one PC only. Done everywhere before time passes. The contents stay as they are.
    /// </summary>
    internal void CloseGaps() { for (int i = 0; i < Objects.Count; i++) Refill(i); }

    private void Refill(int i)
    {
        var shape = Shape.Of(Objects[i].GetType());
        if (shape.Unordered) shape.Write(Objects[i], At(i));
    }

    /// <summary>Puts another PC's change into the campaign this picture was taken from. Throws when it doesn't fit; the campaign is then to be handed over anew.</summary>
    internal void Put(byte[] changes)
    {
        using var z = new DeflateStream(new MemoryStream(changes), CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(z, 65536), Encoding.UTF8);
        var strings = new List<string>();
        string Text()
        {
            ulong k = Var(r);
            if (k > 0) return strings[(int)k - 1];
            string s = r.ReadString(); strings.Add(s); return s;
        }
        int Size(ulong v) => v > 5_000_000 ? throw new InvalidDataException("broken change") : (int)v;
        if (Size(Var(r)) != Objects.Count) throw new InvalidDataException("the change was made in another state of the campaign");
        var all = new List<object>(Objects);
        int fresh = Size(Var(r));
        for (int i = 0; i < fresh; i++)
        {
            var type = Type.GetType(Text(), Find, null, false); int extra = Size(Var(r));
            if (!FieldRules.Allowed(type) || type.IsAbstract) throw new InvalidDataException("a change names a type it may not");
            all.Add(Shape.Of(type).Make(extra));
        }
        var ids = new int[Size(Var(r))];
        for (int i = 0; i < ids.Length; i++) { ids[i] = Size(Var(r)); if (ids[i] >= Objects.Count) throw new InvalidDataException("broken change"); }
        var work = new List<(object, Cursor)>();
        void Contents(object o)
        {
            var c = new Cursor { Nums = new long[Size(Var(r))], Refs = new object[Size(Var(r))] };
            for (int k = 0; k < c.Nums.Length; k++) { ulong v = Var(r); c.Nums[k] = (long)(v >> 1) ^ -(long)(v & 1); }
            for (int k = 0; k < c.Refs.Length; k++)
            {
                byte tag = r.ReadByte();
                c.Refs[k] = tag == 0 ? null : tag == 1 ? Text() : tag == 2 ? all[Size(Var(r))] : Boxed(r, tag);
            }
            work.Add((o, c));
        }
        for (int i = 0; i < fresh; i++) Contents(all[Objects.Count + i]);
        foreach (int id in ids) Contents(all[id]);
        // Everything has been read before anything is changed. New objects come last, so a key is whole before it is put into a map... except
        // that maps with new objects as keys don't occur: keys are names and numbers.
        foreach (var (o, c) in work) Shape.Of(o.GetType()).Write(o, c);
    }

    /// <summary>The objects of this picture that a change writes to.</summary>
    internal List<object> Touched(byte[] changes)
    {
        using var z = new DeflateStream(new MemoryStream(changes), CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(z, 65536), Encoding.UTF8);
        if (Var(r) != (ulong)Objects.Count) throw new InvalidDataException("the change was made in another state of the campaign");
        for (ulong fresh = Var(r); fresh > 0; fresh--) { if (Var(r) == 0) r.ReadString(); Var(r); }
        var list = new List<object>();
        for (ulong n = Var(r); n > 0; n--) { ulong id = Var(r); if (id >= (ulong)Objects.Count) throw new InvalidDataException("broken change"); list.Add(Objects[(int)id]); }
        return list;
    }

    /// <summary>Whether two changes, both made to this picture, write to different objects.</summary>
    internal bool Apart(byte[] a, byte[] b) { var set = new HashSet<object>(Touched(a), new ByReference()); foreach (var o in Touched(b)) if (set.Contains(o)) return false; return true; }

    /// <summary>A change that changes nothing, for an order that came to nothing.</summary>
    internal static byte[] Nothing(StateGraph at)
    {
        var packed = new MemoryStream();
        using (var w = new BinaryWriter(new DeflateStream(packed, CompressionLevel.Fastest, true))) { Var(w, (ulong)at.Objects.Count); Var(w, 0); Var(w, 0); }
        return packed.ToArray();
    }

    internal static HashSet<object> Set() => new HashSet<object>(new ByReference());

    /// <summary>Sets the campaign back to this picture.</summary>
    internal void Restore()
    {
        var one = new StateGraph(4, 256, 256);
        for (int i = 0; i < Objects.Count; i++)
        {
            var o = Objects[i]; var shape = Shape.Of(o.GetType());
            one._n = one._r = 0; one.Objects.Clear(); one._ids.Clear();
            shape.Read(o, one);
            one._numAt[0] = one._refAt[0] = 0; one._numAt[1] = one._n; one._refAt[1] = one._r;
            if (!Same(this, i, one, 0)) shape.Write(o, At(i));
        }
    }

    // ---------------- helpers ----------------

    private string Describe(int i, StateGraph now, int j)
    {
        var o = Objects[i]; var t = o.GetType(); string name = TypeShort(t);
        if (t.IsGenericType || t.IsArray) return name + " " + Owner(o);
        var parts = new List<string>();
        foreach (var f in FieldRules.Of(t))
        {
            var one = new StateGraph(4, 64, 64); var v = f.GetValue(o);
            if (v != null && FieldRules.Plain(v.GetType())) parts.Add(f.Name + "=" + v);
        }
        return name + " {" + string.Join(", ", parts).Replace("\n", " ") + "}";
    }

    private string Owner(object o)
    {
        for (int i = 0; i < Objects.Count; i++)
            for (int k = _refAt[i]; k < _refAt[i + 1]; k++)
                if (ReferenceEquals(_refs[k], o))
                {
                    var p = Objects[i];
                    if (p.GetType().IsGenericType) return "in " + TypeShort(p.GetType()) + " " + Owner(p);
                    foreach (var f in FieldRules.Of(p.GetType())) if (ReferenceEquals(f.GetValue(p), o)) return p.GetType().Name + "." + f.Name;
                    return p.GetType().Name;
                }
        return "?";
    }

    private static string TypeShort(Type t) => t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", Array.ConvertAll(t.GetGenericArguments(), TypeShort)) + ">" : t.Name;

    private static string TypeName(Type t) => t.AssemblyQualifiedName is var n && t.Assembly == typeof(object).Assembly && !t.IsGenericType && !t.IsArray ? t.FullName : n;

    /// <summary>By simple name, so that a different version number or .NET library name doesn't matter.</summary>
    private static System.Reflection.Assembly Find(System.Reflection.AssemblyName name)
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == name.Name) return a;
        return null;
    }

    private static void Var(BinaryWriter w, ulong v) { while (v >= 128) { w.Write((byte)(v | 128)); v >>= 7; } w.Write((byte)v); }
    private static ulong Var(BinaryReader r)
    {
        ulong v = 0;
        for (int s = 0; s < 70; s += 7) { byte b = r.ReadByte(); v |= (ulong)(b & 127) << s; if (b < 128) return v; }
        throw new InvalidDataException("broken number");
    }

    private static void Boxed(BinaryWriter w, object o)
    {
        switch (o)
        {
            case int i: w.Write((byte)10); w.Write(i); break;
            case double d: w.Write((byte)11); w.Write(d); break;
            case bool b: w.Write((byte)12); w.Write(b); break;
            case long l: w.Write((byte)13); w.Write(l); break;
            case decimal m: w.Write((byte)14); w.Write(m); break;
            case Guid g: w.Write((byte)15); w.Write(g.ToByteArray()); break;
            default: throw new InvalidOperationException("cannot send a " + o.GetType().FullName);
        }
    }

    private static object Boxed(BinaryReader r, byte tag) => tag switch
    {
        10 => r.ReadInt32(), 11 => r.ReadDouble(), 12 => r.ReadBoolean(), 13 => r.ReadInt64(), 14 => r.ReadDecimal(), 15 => new Guid(r.ReadBytes(16)),
        _ => throw new InvalidDataException("broken change"),
    };
}
