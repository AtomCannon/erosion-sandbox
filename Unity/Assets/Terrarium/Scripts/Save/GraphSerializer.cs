using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// Writes a whole object graph (the society, the land summaries, the herds, the structure map) to a
    /// stream and reads it back: every field of every object, shared references and cycles kept, lambdas
    /// kept as their method and captured variables. Objects are written breadth-first, so long chains
    /// (parents, partners, households) never run deep on the stack. Fields are stored by name and values
    /// carry their own tags, so a save still loads after fields are added, removed or reordered.
    /// Unity objects (textures, the simulation component) are not stored: fields of a registered external
    /// type are reconnected on load, the rest come back empty.
    /// </summary>
    public static class GraphSerializer
    {
        const int Magic = 0x54474753;   // "SGGT"
        enum Tag : byte
        {
            Null, Ref, External, Bool, Byte, SByte, Int16, UInt16, Int32, UInt32, Int64, UInt64, Single, Double, Char, String, Enum,
            Struct, Delegate, Vector2, Vector3, Vector4, Color, Vector2Int, Unknown
        }
        enum Kind : byte { Object, Array, List, Dict, Set, PrimArray }

        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();

        static FieldInfo[] Fields(Type t)
        {
            if (fieldCache.TryGetValue(t, out var f)) return f;
            var list = new List<FieldInfo>();
            for (var x = t; x != null && x != typeof(object); x = x.BaseType)
                foreach (var fi in x.GetFields(All | BindingFlags.DeclaredOnly))
                    if (!fi.IsNotSerialized && !fi.IsLiteral) list.Add(fi);
            return fieldCache[t] = list.ToArray();
        }

        static string TypeName(Type t) => t.Assembly == typeof(GraphSerializer).Assembly ? t.FullName : t.AssemblyQualifiedName;

        static bool IsPrim(Type t) => t == typeof(float) || t == typeof(int) || t == typeof(byte) || t == typeof(ushort) || t == typeof(short)
                                   || t == typeof(uint) || t == typeof(long) || t == typeof(double) || t == typeof(bool) || t == typeof(sbyte) || t == typeof(ulong) || t == typeof(char);

        // ======================================================================== writing
        sealed class Writer
        {
            readonly BinaryWriter w;
            readonly Dictionary<object, int> ids = new Dictionary<object, int>(RefEq.I);
            readonly Queue<object> todo = new Queue<object>();
            readonly Dictionary<Type, int> types = new Dictionary<Type, int>();
            readonly List<Type> typeList = new List<Type>();
            readonly IList<object> externals;
            public Writer(BinaryWriter w, IList<object> externals) { this.w = w; this.externals = externals; }

            public int TypeIndex(Type t)
            {
                if (types.TryGetValue(t, out int i)) return i;
                i = typeList.Count; typeList.Add(t); types[t] = i; return i;
            }

            public void WriteTypes(BinaryWriter o)
            {
                o.Write(typeList.Count);
                foreach (var t in typeList)
                {
                    o.Write(TypeName(t));
                    bool fielded = !t.IsArray && !t.IsEnum && !IsCollection(t);
                    var fs = fielded ? Fields(t) : new FieldInfo[0];
                    o.Write(fs.Length);
                    foreach (var f in fs) o.Write(f.Name);
                }
            }

            public void Run(object root)
            {
                Value(root, typeof(object));
                while (todo.Count > 0)
                {
                    var o = todo.Dequeue();
                    w.Write(ids[o]);
                    Body(o);
                }
                w.Write(-1);
            }

            void Body(object o)
            {
                var t = o.GetType();
                if (t.IsArray)
                {
                    var et = t.GetElementType();
                    var a = (Array)o;
                    if (IsPrim(et)) { var bytes = new byte[Buffer.ByteLength(a)]; Buffer.BlockCopy(a, 0, bytes, 0, bytes.Length); w.Write(bytes.Length); w.Write(bytes); return; }
                    foreach (var x in a) Value(x, et);
                    return;
                }
                if (o is IList list && t.IsGenericType) { var et = t.GetGenericArguments()[0]; w.Write(list.Count); foreach (var x in list) Value(x, et); return; }
                if (o is IDictionary dict) { var ga = t.GetGenericArguments(); w.Write(dict.Count); foreach (DictionaryEntry e in dict) { Value(e.Key, ga[0]); Value(e.Value, ga[1]); } return; }
                if (IsSet(t)) { var et = t.GetGenericArguments()[0]; var items = new List<object>(); foreach (var x in (IEnumerable)o) items.Add(x); w.Write(items.Count); foreach (var x in items) Value(x, et); return; }
                foreach (var f in Fields(t)) Value(f.GetValue(o), f.FieldType);
            }

            public void Value(object v, Type declared)
            {
                if (v == null) { w.Write((byte)Tag.Null); return; }
                var t = v.GetType();
                if (v is UnityEngine.Object uo)
                {
                    int k = externals.IndexOf(uo);
                    if (k >= 0) { w.Write((byte)Tag.External); w.Write(k); } else w.Write((byte)Tag.Null);
                    return;
                }
                switch (v)
                {
                    case bool b: w.Write((byte)Tag.Bool); w.Write(b); return;
                    case byte b: w.Write((byte)Tag.Byte); w.Write(b); return;
                    case sbyte b: w.Write((byte)Tag.SByte); w.Write(b); return;
                    case short s: w.Write((byte)Tag.Int16); w.Write(s); return;
                    case ushort s: w.Write((byte)Tag.UInt16); w.Write(s); return;
                    case int i when !t.IsEnum: w.Write((byte)Tag.Int32); w.Write(i); return;
                    case uint i when !t.IsEnum: w.Write((byte)Tag.UInt32); w.Write(i); return;
                    case long l when !t.IsEnum: w.Write((byte)Tag.Int64); w.Write(l); return;
                    case ulong l when !t.IsEnum: w.Write((byte)Tag.UInt64); w.Write(l); return;
                    case float f: w.Write((byte)Tag.Single); w.Write(f); return;
                    case double d: w.Write((byte)Tag.Double); w.Write(d); return;
                    case char c: w.Write((byte)Tag.Char); w.Write(c); return;
                    case string s: w.Write((byte)Tag.String); w.Write(s); return;
                    case Vector2 a: w.Write((byte)Tag.Vector2); w.Write(a.x); w.Write(a.y); return;
                    case Vector3 a: w.Write((byte)Tag.Vector3); w.Write(a.x); w.Write(a.y); w.Write(a.z); return;
                    case Vector4 a: w.Write((byte)Tag.Vector4); w.Write(a.x); w.Write(a.y); w.Write(a.z); w.Write(a.w); return;
                    case Color a: w.Write((byte)Tag.Color); w.Write(a.r); w.Write(a.g); w.Write(a.b); w.Write(a.a); return;
                    case Vector2Int a: w.Write((byte)Tag.Vector2Int); w.Write(a.x); w.Write(a.y); return;
                }
                if (t.IsEnum) { w.Write((byte)Tag.Enum); w.Write(Convert.ToInt64(v)); return; }
                if (v is Delegate del)
                {
                    var list = del.GetInvocationList();
                    var d = list[list.Length - 1];
                    if (d.Target is UnityEngine.Object) { w.Write((byte)Tag.Null); return; }
                    w.Write((byte)Tag.Delegate);
                    w.Write(TypeIndex(t));
                    w.Write(TypeName(d.Method.DeclaringType));
                    w.Write(d.Method.Name);
                    Value(d.Target, typeof(object));
                    return;
                }
                if (t.IsValueType)
                {
                    w.Write((byte)Tag.Struct); w.Write(TypeIndex(t));
                    foreach (var f in Fields(t)) Value(f.GetValue(v), f.FieldType);
                    return;
                }
                // Unity's own classes (meshes, materials, buffers) are rebuilt, not saved; arrays of its plain
                // structs (Vector4[], Color[]) are ordinary data and are saved
                var nsT = t.IsArray ? t.GetElementType() : t;
                bool unityClass = nsT.Namespace != null && nsT.Namespace.StartsWith("UnityEngine") && !(t.IsArray && nsT.IsValueType);
                if (t.IsPointer || typeof(IntPtr) == t || unityClass || typeof(IDisposable).IsAssignableFrom(t) && !IsCollection(t))
                { w.Write((byte)Tag.Null); return; }
                // a reference: its body comes later
                w.Write((byte)Tag.Ref);
                if (ids.TryGetValue(v, out int id)) { w.Write(id); return; }
                id = ids.Count; ids[v] = id; todo.Enqueue(v);
                w.Write(id);
                w.Write(TypeIndex(t));
                w.Write(t.IsArray ? ((Array)v).Length : -1);
            }
        }

        static bool IsSet(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HashSet<>);
        static bool IsCollection(Type t) => t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(List<>) || t.GetGenericTypeDefinition() == typeof(Dictionary<,>) || IsSet(t));

        sealed class RefEq : IEqualityComparer<object>
        {
            public static readonly RefEq I = new RefEq();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }

        public static void Save(Stream s, object root, IList<object> externals)
        {
            var body = new MemoryStream();
            var bw = new BinaryWriter(body);
            var wr = new Writer(bw, externals);
            wr.Run(root);
            bw.Flush();
            var o = new BinaryWriter(s);
            o.Write(Magic);
            wr.WriteTypes(o);
            o.Write(body.Length);
            body.Position = 0; body.CopyTo(s);
            o.Flush();
        }

        // ======================================================================== reading
        sealed class TypeEntry { public string name; public Type type; public string[] fieldNames; public FieldInfo[] map; }

        sealed class Reader
        {
            readonly BinaryReader r;
            readonly List<TypeEntry> types;
            readonly Dictionary<int, object> objs = new Dictionary<int, object>();
            readonly Dictionary<int, TypeEntry> objType = new Dictionary<int, TypeEntry>();
            readonly IList<object> externals;
            public int lostDelegates, lostTypes;
            public Reader(BinaryReader r, List<TypeEntry> types, IList<object> externals) { this.r = r; this.types = types; this.externals = externals; }

            public object Run()
            {
                var root = Value();
                while (true)
                {
                    int id = r.ReadInt32();
                    if (id < 0) break;
                    Body(id);
                }
                return root;
            }

            object Create(TypeEntry te, int len)
            {
                var t = te.type;
                if (t == null) return null;
                if (t.IsArray) return Array.CreateInstance(t.GetElementType(), Mathf.Max(0, len));
                try
                {
                    var ctor = t.GetConstructor(All, null, Type.EmptyTypes, null);
                    if (ctor != null) return ctor.Invoke(null);
                }
                catch { }
                return FormatterServices.GetUninitializedObject(t);
            }

            void Body(int id)
            {
                objs.TryGetValue(id, out var o);
                var te = objType[id];
                var t = te.type;
                if (t != null && t.IsArray)
                {
                    var et = t.GetElementType(); var a = (Array)o;
                    if (IsPrim(et)) { int n = r.ReadInt32(); var bytes = r.ReadBytes(n); Buffer.BlockCopy(bytes, 0, a, 0, Mathf.Min(n, Buffer.ByteLength(a))); return; }
                    for (int i = 0; i < a.Length; i++) a.SetValue(Fit(Value(), et), i);
                    return;
                }
                if (t != null && t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
                {
                    var et = t.GetGenericArguments()[0]; var list = (IList)o; list.Clear();
                    int n = r.ReadInt32(); for (int i = 0; i < n; i++) list.Add(Fit(Value(), et));
                    return;
                }
                if (t != null && t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                {
                    var ga = t.GetGenericArguments(); var d = (IDictionary)o; d.Clear();
                    int n = r.ReadInt32(); for (int i = 0; i < n; i++) { var k = Fit(Value(), ga[0]); var v = Fit(Value(), ga[1]); if (k != null) d[k] = v; }
                    return;
                }
                if (t != null && IsSet(t))
                {
                    var et = t.GetGenericArguments()[0]; var add = t.GetMethod("Add"); t.GetMethod("Clear").Invoke(o, null);
                    int n = r.ReadInt32(); for (int i = 0; i < n; i++) add.Invoke(o, new[] { Fit(Value(), et) });
                    return;
                }
                if (t == null && te.fieldNames.Length == 0)
                {
                    // an unknown collection: we cannot tell its layout, so the save cannot be read past here
                    throw new InvalidDataException("A saved collection type no longer exists: " + te.name);
                }
                for (int i = 0; i < te.fieldNames.Length; i++)
                {
                    var v = Value();
                    var f = te.map?[i];
                    if (f == null || o == null) continue;
                    try { f.SetValue(o, Fit(v, f.FieldType)); } catch { }
                }
                // fields added since the save was made: their initializers never ran, so give empty lists, sets
                // and dictionaries rather than leave them null
                if (o != null && t != null && !t.IsArray && !IsCollection(t))
                    foreach (var f in Fields(t))
                        if (IsCollection(f.FieldType) && f.GetValue(o) == null)
                            try { f.SetValue(o, Activator.CreateInstance(f.FieldType)); } catch { }
            }

            public object Value()
            {
                var tag = (Tag)r.ReadByte();
                switch (tag)
                {
                    case Tag.Null: return null;
                    case Tag.External: { int k = r.ReadInt32(); return k < externals.Count ? externals[k] : null; }
                    case Tag.Bool: return r.ReadBoolean();
                    case Tag.Byte: return r.ReadByte();
                    case Tag.SByte: return r.ReadSByte();
                    case Tag.Int16: return r.ReadInt16();
                    case Tag.UInt16: return r.ReadUInt16();
                    case Tag.Int32: return r.ReadInt32();
                    case Tag.UInt32: return r.ReadUInt32();
                    case Tag.Int64: return r.ReadInt64();
                    case Tag.UInt64: return r.ReadUInt64();
                    case Tag.Single: return r.ReadSingle();
                    case Tag.Double: return r.ReadDouble();
                    case Tag.Char: return r.ReadChar();
                    case Tag.String: return r.ReadString();
                    case Tag.Enum: return new EnumValue { v = r.ReadInt64() };
                    case Tag.Vector2: return new Vector2(r.ReadSingle(), r.ReadSingle());
                    case Tag.Vector3: return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    case Tag.Vector4: return new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    case Tag.Color: return new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    case Tag.Vector2Int: return new Vector2Int(r.ReadInt32(), r.ReadInt32());
                    case Tag.Struct:
                    {
                        var te = types[r.ReadInt32()];
                        object s = te.type != null ? Activator.CreateInstance(te.type) : null;
                        for (int i = 0; i < te.fieldNames.Length; i++)
                        {
                            var v = Value(); var f = te.map?[i];
                            if (f != null && s != null) try { f.SetValue(s, Fit(v, f.FieldType)); } catch { }
                        }
                        return s;
                    }
                    case Tag.Delegate:
                    {
                        var te = types[r.ReadInt32()];
                        string decl = r.ReadString(), method = r.ReadString();
                        var target = Value();
                        try
                        {
                            var dt = FindType(decl);
                            if (te.type == null || dt == null) { lostDelegates++; return null; }
                            var mi = dt.GetMethod(method, All | BindingFlags.Static);
                            if (mi == null) { lostDelegates++; return null; }
                            if (mi.IsStatic) return Delegate.CreateDelegate(te.type, mi);
                            if (target == null)
                            {
                                // a lambda that captured nothing lives on a static cache object
                                var cache = dt.GetField("<>9", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                                target = cache?.GetValue(null);
                            }
                            return target == null ? null : Delegate.CreateDelegate(te.type, target, mi);
                        }
                        catch { lostDelegates++; return null; }
                    }
                    case Tag.Ref:
                    {
                        int id = r.ReadInt32();
                        if (objs.TryGetValue(id, out var o)) return o;
                        if (objType.ContainsKey(id)) return null;   // known but not creatable
                        var te = types[r.ReadInt32()];
                        int len = r.ReadInt32();
                        o = Create(te, len);
                        if (te.type == null) lostTypes++;
                        objs[id] = o; objType[id] = te;
                        return o;
                    }
                    default: throw new InvalidDataException("Bad tag in save: " + tag);
                }
            }
        }

        sealed class EnumValue { public long v; }

        static object Fit(object v, Type t)
        {
            if (v == null) return t.IsValueType && Nullable.GetUnderlyingType(t) == null ? Activator.CreateInstance(t) : null;
            var u = Nullable.GetUnderlyingType(t) ?? t;
            if (v is EnumValue ev) return u.IsEnum ? Enum.ToObject(u, ev.v) : IsPrim(u) ? Convert.ChangeType(ev.v, u) : null;
            if (u.IsInstanceOfType(v)) return v;
            if (u.IsEnum && IsPrim(v.GetType())) return Enum.ToObject(u, Convert.ToInt64(v));
            if (IsPrim(u) && IsPrim(v.GetType())) try { return Convert.ChangeType(v, u); } catch { return Activator.CreateInstance(u); }
            return t.IsValueType ? Activator.CreateInstance(t) : null;
        }

        static readonly Dictionary<string, Type> typeByName = new Dictionary<string, Type>();
        static Type FindType(string name)
        {
            if (typeByName.TryGetValue(name, out var t)) return t;
            t = Type.GetType(name, false) ?? typeof(GraphSerializer).Assembly.GetType(name, false);
            return typeByName[name] = t;
        }

        public static object Load(Stream s, IList<object> externals, out string report)
        {
            var r = new BinaryReader(s);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("Not a terrarium society save");
            int nt = r.ReadInt32();
            var types = new List<TypeEntry>(nt);
            for (int i = 0; i < nt; i++)
            {
                var te = new TypeEntry { name = r.ReadString() };
                te.type = FindType(te.name);
                int nf = r.ReadInt32(); te.fieldNames = new string[nf];
                for (int k = 0; k < nf; k++) te.fieldNames[k] = r.ReadString();
                if (te.type != null)
                {
                    var byName = new Dictionary<string, FieldInfo>();
                    foreach (var f in Fields(te.type)) byName[f.Name] = f;
                    te.map = new FieldInfo[nf];
                    for (int k = 0; k < nf; k++) byName.TryGetValue(te.fieldNames[k], out te.map[k]);
                }
                types.Add(te);
            }
            r.ReadInt64();   // body length
            var rd = new Reader(r, types, externals);
            var root = rd.Run();
            report = rd.lostDelegates + rd.lostTypes > 0 ? $"{rd.lostDelegates} unfinished tasks and {rd.lostTypes} objects could not be restored" : "";
            return root;
        }
    }
}
