using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace Pacific2027.Coop;

/// <summary>The contents of one object, laid out flat: numbers, and references (strings, other objects, boxed values).</summary>
internal sealed class Cursor
{
    internal long[] Nums; internal int N;
    internal object[] Refs; internal int R;
    internal long Num() => Nums[N++];
    internal object Ref() => Refs[R++];
    internal int Count() { long n = Num(); if (n < 0 || n > 5_000_000) throw new InvalidOperationException("broken count"); return (int)n; }
}

/// <summary>How the values of one type are read into a <see cref="StateGraph"/> and written back.</summary>
internal abstract class Codec<T>
{
    internal abstract void Read(T value, StateGraph g);
    internal abstract T Write(Cursor c);

    private static Codec<T> _of;
    internal static Codec<T> Of => _of ??= (Codec<T>)Codecs.Make(typeof(T));
}

internal static class Codecs
{
    internal static object Make(Type t)
    {
        if (t == typeof(double)) return new NumCodec<double>(BitConverter.DoubleToInt64Bits, BitConverter.Int64BitsToDouble);
        if (t == typeof(float)) return new NumCodec<float>(v => BitConverter.DoubleToInt64Bits(v), v => (float)BitConverter.Int64BitsToDouble(v));
        if (t == typeof(bool)) return new NumCodec<bool>(v => v ? 1 : 0, v => v != 0);
        if (t == typeof(DateTime)) return new NumCodec<DateTime>(v => v.Ticks | ((long)v.Kind << 62), v => new DateTime(v & 0x3FFFFFFFFFFFFFFF, (DateTimeKind)((ulong)v >> 62)));
        if (t == typeof(TimeSpan)) return new NumCodec<TimeSpan>(v => v.Ticks, v => new TimeSpan(v));
        if (t.IsEnum || t.IsPrimitive)
        {
            var a = Expression.Parameter(t); var b = Expression.Parameter(typeof(long));
            return Activator.CreateInstance(typeof(NumCodec<>).MakeGenericType(t), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[]
            {
                Expression.Lambda(Expression.Convert(a, typeof(long)), a).Compile(),
                Expression.Lambda(Expression.Convert(b, t), b).Compile(),
            }, null);
        }
        if (Nullable.GetUnderlyingType(t) is Type inner) return Activator.CreateInstance(typeof(MaybeCodec<>).MakeGenericType(inner), true);
        if (t == typeof(decimal) || t == typeof(Guid)) return Activator.CreateInstance(typeof(RefCodec<>).MakeGenericType(t), true);
        if (t.IsValueType) return Activator.CreateInstance(typeof(StructCodec<>).MakeGenericType(t), true);
        return Activator.CreateInstance(typeof(RefCodec<>).MakeGenericType(t), true);
    }
}

internal sealed class NumCodec<T> : Codec<T>
{
    private readonly Func<T, long> _to; private readonly Func<long, T> _from;
    internal NumCodec(Func<T, long> to, Func<long, T> from) { _to = to; _from = from; }
    internal override void Read(T value, StateGraph g) => g.Num(_to(value));
    internal override T Write(Cursor c) => _from(c.Num());
}

internal sealed class RefCodec<T> : Codec<T>
{
    internal override void Read(T value, StateGraph g) => g.Ref(value);
    internal override T Write(Cursor c) => (T)c.Ref();
}

internal sealed class MaybeCodec<T> : Codec<T?> where T : struct
{
    internal override void Read(T? value, StateGraph g) { g.Num(value.HasValue ? 1 : 0); if (value.HasValue) Codec<T>.Of.Read(value.Value, g); }
    internal override T? Write(Cursor c) => c.Num() == 0 ? null : Codec<T>.Of.Write(c);
}

internal sealed class StructCodec<T> : Codec<T>
{
    private readonly Field<T>[] _fields = Field<T>.All();
    internal override void Read(T value, StateGraph g) { foreach (var f in _fields) f.Read(value, g); }
    internal override T Write(Cursor c)
    {
        object box = default(T);
        foreach (var f in _fields) f.Write(box, c);
        return (T)box;
    }
}

internal abstract class Field<TOwner>
{
    internal abstract void Read(TOwner owner, StateGraph g);
    internal abstract void Write(object owner, Cursor c);

    internal static Field<TOwner>[] All() => FieldRules.Of(typeof(TOwner))
        .Select(f => (Field<TOwner>)Activator.CreateInstance(typeof(Field<,>).MakeGenericType(typeof(TOwner), f.FieldType), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { f }, null))
        .ToArray();
}

internal sealed class Field<TOwner, T> : Field<TOwner>
{
    private readonly FieldInfo _field; private readonly Func<TOwner, T> _get; private Codec<T> _codec;
    internal Field(FieldInfo f)
    {
        _field = f;
        var o = Expression.Parameter(typeof(TOwner));
        _get = Expression.Lambda<Func<TOwner, T>>(Expression.Field(f.DeclaringType == typeof(TOwner) ? (Expression)o : Expression.Convert(o, f.DeclaringType), f), o).Compile();
    }
    internal override void Read(TOwner owner, StateGraph g) => (_codec ??= Codec<T>.Of).Read(_get(owner), g);
    internal override void Write(object owner, Cursor c) => _field.SetValue(owner, (_codec ??= Codec<T>.Of).Write(c));
}

/// <summary>
/// Which fields belong to the campaign: those the core saves, plus the plain counters it keeps unsaved (a cache is told by them that
/// something changed). Not the unsaved caches themselves, and nothing that only this PC's screen uses.
/// </summary>
internal static class FieldRules
{
    private static readonly HashSet<string> Never = new HashSet<string>
    {
        "Contact.Track", "CommandTree._stamp", "CommandTree._stamped", "CommandTree._fullSyncDue",
        "DivisionState.CellIdLooked", "DivisionState.CellIndexLooked", "DivisionState.TemplateNation", "DivisionState.TemplateType",
        "LessonState.OpenedStep",
        // Each player's own screen: what has been read or shown, and the clock's stops.
        "CampaignState.Messages", "CampaignState.FeedSeen", "CampaignState.VictoryShown", "WarWillState.PauseNow",
        // Worked out when a window asks for it, on each PC by itself.
        "Engagement.Estimates", "CommandNode.HuntedJob", "CommandNode.HuntedId", "CommandNode.HuntedPhase",
    };

    internal static List<FieldInfo> Of(Type type)
    {
        var list = new List<FieldInfo>();
        for (var t = type; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                if (typeof(Delegate).IsAssignableFrom(f.FieldType) || f.FieldType.Name == "CampaignDefinition") continue;
                if (f.IsNotSerialized && !Plain(f.FieldType)) continue;
                if (Never.Contains(t.Name + "." + f.Name)) continue;
                list.Add(f);
            }
        return list;
    }

    internal static bool Plain(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(DateTime) || t == typeof(TimeSpan) || t == typeof(decimal) || t == typeof(Guid)
        || (Nullable.GetUnderlyingType(t) is Type inner && Plain(inner));

    /// <summary>The other PC names the type of each new object. Only the campaign's own types and plain collections of them are made.</summary>
    internal static bool Allowed(Type t)
    {
        if (t == null || typeof(Delegate).IsAssignableFrom(t) || t.IsPointer || t.IsByRef) return false;
        if (Plain(t)) return true;
        if (t.IsArray) return t.GetArrayRank() == 1 && Allowed(t.GetElementType());
        if (t.IsGenericType && !t.GetGenericArguments().All(Allowed)) return false;
        string ns = t.Namespace ?? "";
        if (ns == "DynamicCampaignMod.Core" || ns.StartsWith("DynamicCampaignMod.Core.", StringComparison.Ordinal) || ns == "Pacific2027.State" || ns == "Pacific2027.Missiles") return true;
        return t.IsGenericType && (ns == "System.Collections.Generic" || (ns == "System" && (t.Name.StartsWith("Tuple`") || t.Name.StartsWith("ValueTuple`"))));
    }
}

/// <summary>How one kind of object (a class or a collection) is read and written. The object stays the same object.</summary>
internal abstract class Shape
{
    private static readonly Dictionary<Type, Shape> Known = new Dictionary<Type, Shape>();

    /// <summary>Its order depends on how it was filled, so both copies must refill it after a change.</summary>
    internal virtual bool Unordered => false;
    internal abstract void Read(object o, StateGraph g);
    internal abstract void Write(object o, Cursor c);
    internal virtual int Extra(object o) => 0;
    internal abstract object Make(int extra);

    internal static Shape Of(Type t)
    {
        if (Known.TryGetValue(t, out var s)) return s;
        return Known[t] = Create(t);
    }

    private static Shape Create(Type t)
    {
        Type open = null; var args = Type.EmptyTypes;
        if (t.IsArray && t.GetArrayRank() == 1) { open = typeof(ArrayShape<>); args = new[] { t.GetElementType() }; }
        else if (t.IsGenericType)
        {
            var d = t.GetGenericTypeDefinition(); args = t.GetGenericArguments();
            if (d == typeof(List<>)) open = typeof(ListShape<>);
            else if (d == typeof(HashSet<>)) open = typeof(SetShape<>);
            else if (d == typeof(SortedSet<>)) open = typeof(SortedSetShape<>);
            else if (d == typeof(Dictionary<,>)) open = typeof(MapShape<,>);
            else if (d == typeof(SortedDictionary<,>)) open = typeof(SortedMapShape<,>);
            else if (d == typeof(SortedList<,>)) open = typeof(SortedListShape<,>);
        }
        if (open != null) return (Shape)Activator.CreateInstance(open.MakeGenericType(args), true);
        if (!FieldRules.Allowed(t)) throw new InvalidOperationException("not a type of the campaign: " + t.FullName);
        return (Shape)Activator.CreateInstance(typeof(ClassShape<>).MakeGenericType(t), true);
    }

    protected static int ComparerCode(object comparer) =>
        comparer is StringComparer ? comparer.Equals(StringComparer.OrdinalIgnoreCase) ? 1 : comparer.Equals(StringComparer.Ordinal) ? 2 : 0 : 0;
    protected static object ComparerOf(int code) => code == 1 ? StringComparer.OrdinalIgnoreCase : code == 2 ? StringComparer.Ordinal : null;
}

internal sealed class ClassShape<T> : Shape where T : class
{
    private readonly Field<T>[] _fields = Field<T>.All();
    private readonly ConstructorInfo _make = typeof(T).GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
    internal override void Read(object o, StateGraph g) { var t = (T)o; foreach (var f in _fields) f.Read(t, g); }
    internal override void Write(object o, Cursor c) { foreach (var f in _fields) f.Write(o, c); }
    internal override object Make(int extra) => _make != null ? _make.Invoke(null) : FormatterServices.GetUninitializedObject(typeof(T));
}

internal sealed class ArrayShape<T> : Shape
{
    internal override void Read(object o, StateGraph g) { var a = (T[])o; g.Num(a.Length); var c = Codec<T>.Of; foreach (var x in a) c.Read(x, g); }
    internal override void Write(object o, Cursor c)
    {
        var a = (T[])o; int n = c.Count(); if (n != a.Length) throw new InvalidOperationException("array length");
        for (int i = 0; i < n; i++) a[i] = Codec<T>.Of.Write(c);
    }
    internal override int Extra(object o) => ((T[])o).Length;
    internal override object Make(int extra) { if (extra < 0 || extra > 5_000_000) throw new InvalidOperationException("array length"); return new T[extra]; }
}

internal sealed class ListShape<T> : Shape
{
    internal override void Read(object o, StateGraph g) { var a = (List<T>)o; int n = a.Count; g.Num(n); var c = Codec<T>.Of; for (int i = 0; i < n; i++) c.Read(a[i], g); }
    internal override void Write(object o, Cursor c) { var a = (List<T>)o; int n = c.Count(); a.Clear(); for (int i = 0; i < n; i++) a.Add(Codec<T>.Of.Write(c)); }
    internal override object Make(int extra) => new List<T>();
}

internal sealed class SetShape<T> : Shape
{
    internal override bool Unordered => true;
    internal override void Read(object o, StateGraph g) { var a = (HashSet<T>)o; g.Num(a.Count); var c = Codec<T>.Of; foreach (var x in a) c.Read(x, g); }
    internal override void Write(object o, Cursor c) { var a = (HashSet<T>)o; int n = c.Count(); a.Clear(); for (int i = 0; i < n; i++) a.Add(Codec<T>.Of.Write(c)); }
    internal override int Extra(object o) => ComparerCode(((HashSet<T>)o).Comparer);
    internal override object Make(int extra) => new HashSet<T>((IEqualityComparer<T>)ComparerOf(extra));
}

internal sealed class SortedSetShape<T> : Shape
{
    internal override void Read(object o, StateGraph g) { var a = (SortedSet<T>)o; g.Num(a.Count); var c = Codec<T>.Of; foreach (var x in a) c.Read(x, g); }
    internal override void Write(object o, Cursor c) { var a = (SortedSet<T>)o; int n = c.Count(); a.Clear(); for (int i = 0; i < n; i++) a.Add(Codec<T>.Of.Write(c)); }
    internal override int Extra(object o) => ComparerCode(((SortedSet<T>)o).Comparer);
    internal override object Make(int extra) => new SortedSet<T>((IComparer<T>)ComparerOf(extra));
}

internal sealed class MapShape<TKey, TValue> : Shape
{
    internal override bool Unordered => true;
    internal override void Read(object o, StateGraph g)
    {
        var a = (Dictionary<TKey, TValue>)o; g.Num(a.Count); var k = Codec<TKey>.Of; var v = Codec<TValue>.Of;
        foreach (var x in a) { k.Read(x.Key, g); v.Read(x.Value, g); }
    }
    internal override void Write(object o, Cursor c)
    {
        var a = (Dictionary<TKey, TValue>)o; int n = c.Count(); a.Clear();
        for (int i = 0; i < n; i++) { var k = Codec<TKey>.Of.Write(c); a.Add(k, Codec<TValue>.Of.Write(c)); }
    }
    internal override int Extra(object o) => ComparerCode(((Dictionary<TKey, TValue>)o).Comparer);
    internal override object Make(int extra) => new Dictionary<TKey, TValue>((IEqualityComparer<TKey>)ComparerOf(extra));
}

internal sealed class SortedMapShape<TKey, TValue> : Shape
{
    internal override void Read(object o, StateGraph g)
    {
        var a = (SortedDictionary<TKey, TValue>)o; g.Num(a.Count); var k = Codec<TKey>.Of; var v = Codec<TValue>.Of;
        foreach (var x in a) { k.Read(x.Key, g); v.Read(x.Value, g); }
    }
    internal override void Write(object o, Cursor c)
    {
        var a = (SortedDictionary<TKey, TValue>)o; int n = c.Count(); a.Clear();
        for (int i = 0; i < n; i++) { var k = Codec<TKey>.Of.Write(c); a.Add(k, Codec<TValue>.Of.Write(c)); }
    }
    internal override int Extra(object o) => ComparerCode(((SortedDictionary<TKey, TValue>)o).Comparer);
    internal override object Make(int extra) => new SortedDictionary<TKey, TValue>((IComparer<TKey>)ComparerOf(extra));
}

internal sealed class SortedListShape<TKey, TValue> : Shape
{
    internal override void Read(object o, StateGraph g)
    {
        var a = (SortedList<TKey, TValue>)o; g.Num(a.Count); var k = Codec<TKey>.Of; var v = Codec<TValue>.Of;
        foreach (var x in a) { k.Read(x.Key, g); v.Read(x.Value, g); }
    }
    internal override void Write(object o, Cursor c)
    {
        var a = (SortedList<TKey, TValue>)o; int n = c.Count(); a.Clear();
        for (int i = 0; i < n; i++) { var k = Codec<TKey>.Of.Write(c); a.Add(k, Codec<TValue>.Of.Write(c)); }
    }
    internal override int Extra(object o) => ComparerCode(((SortedList<TKey, TValue>)o).Comparer);
    internal override object Make(int extra) => new SortedList<TKey, TValue>((IComparer<TKey>)ComparerOf(extra));
}
