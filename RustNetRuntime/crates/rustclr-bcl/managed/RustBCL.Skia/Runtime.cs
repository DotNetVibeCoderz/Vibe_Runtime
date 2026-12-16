using System;
using System.Collections;
using System.Collections.Generic;

namespace SkiaSharp
{
    /// <summary>SkSL runtime effects, interpreted per pixel by rustclr-canvas
    /// (sksl.rs): shaders, colour filters and blenders. Arrays, structs and
    /// colour-filter/blender children are not supported; the compile error
    /// says so with its line.</summary>
    public class SKRuntimeEffect : SKObject
    {
        internal readonly int Id;
        internal readonly string Kind;
        readonly List<string> uniforms = new List<string>();
        readonly List<string> children = new List<string>();
        internal readonly List<(string Name, int Offset, int Count, int Rows, int Cols, bool Color)> Layout = new List<(string, int, int, int, int, bool)>();

        SKRuntimeEffect(int id)
        {
            Id = id;
            string info = CanvasPal.SkslInfo(id) ?? "";
            string[] parts = info.Split(';');
            Kind = parts.Length > 0 ? parts[0] : "";
            for (int i = 1; i < parts.Length; i++)
            {
                string[] f = parts[i].Split(' ');
                if (f[0] == "u" && f.Length >= 7)
                {
                    Layout.Add((f[1], int.Parse(f[2]), int.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5]), f[6] == "1"));
                    uniforms.Add(f[1]);
                }
                else if (f[0] == "c" && f.Length >= 2) children.Add(f[1]);
            }
            UniformSize = 0;
            foreach (var u in Layout) UniformSize = Math.Max(UniformSize, (u.Offset + u.Count) * 4);
        }

        static SKRuntimeEffect Make(string sksl, string kind, out string errors)
        {
            if (sksl == null) throw new ArgumentNullException(nameof(sksl));
            int id = CanvasPal.SkslCompile(sksl);
            if (id == 0) { errors = CanvasPal.SkslError(); return null; }
            SKRuntimeEffect e = new SKRuntimeEffect(id);
            if (kind != null && e.Kind != kind)
            {
                errors = "main must have the signature of a " + (kind == "shader" ? "shader: half4 main(float2 coord)" : kind == "colorfilter" ? "color filter: half4 main(half4 color)" : "blender: half4 main(half4 src, half4 dst)");
                return null;
            }
            errors = null;
            return e;
        }

        public static SKRuntimeEffect CreateShader(string sksl, out string errors) => Make(sksl, "shader", out errors);
        public static SKRuntimeEffect CreateColorFilter(string sksl, out string errors) => Make(sksl, "colorfilter", out errors);
        public static SKRuntimeEffect CreateBlender(string sksl, out string errors) => Make(sksl, "blender", out errors);
        [Obsolete("Use CreateShader, CreateColorFilter or CreateBlender.")]
        public static SKRuntimeEffect Create(string sksl, out string errors) => Make(sksl, null, out errors);

        public static SKRuntimeShaderBuilder BuildShader(string sksl)
        {
            SKRuntimeEffect e = CreateShader(sksl, out string err);
            if (e == null) throw new ArgumentException(err, nameof(sksl));
            return new SKRuntimeShaderBuilder(e);
        }
        public static SKRuntimeColorFilterBuilder BuildColorFilter(string sksl)
        {
            SKRuntimeEffect e = CreateColorFilter(sksl, out string err);
            if (e == null) throw new ArgumentException(err, nameof(sksl));
            return new SKRuntimeColorFilterBuilder(e);
        }
        public static SKRuntimeBlenderBuilder BuildBlender(string sksl)
        {
            SKRuntimeEffect e = CreateBlender(sksl, out string err);
            if (e == null) throw new ArgumentException(err, nameof(sksl));
            return new SKRuntimeBlenderBuilder(e);
        }

        public int UniformSize { get; }
        public IReadOnlyList<string> Children => children;
        public IReadOnlyList<string> Uniforms => uniforms;
        public bool IsOpaque => false;

        float[] Data(SKRuntimeEffectUniforms u) => u == null ? new float[Math.Max(0, UniformSize / 4)] : u.Values();

        SKShader[] Kids(SKRuntimeEffectChildren c)
        {
            SKShader[] k = new SKShader[children.Count];
            if (c != null)
                for (int i = 0; i < k.Length; i++) k[i] = c.Get(i);
            return k;
        }

        public SKShader ToShader() => ToShader(null, null, SKMatrix.Identity);
        public SKShader ToShader(SKRuntimeEffectUniforms uniforms) => ToShader(uniforms, null, SKMatrix.Identity);
        public SKShader ToShader(SKRuntimeEffectUniforms uniforms, SKRuntimeEffectChildren children) => ToShader(uniforms, children, SKMatrix.Identity);
        public SKShader ToShader(SKRuntimeEffectUniforms uniforms, SKRuntimeEffectChildren children, SKMatrix localMatrix)
        {
            if (Kind != "shader") throw new InvalidOperationException("This effect is not a shader.");
            return SKShader.Runtime(this, Data(uniforms), Kids(children), localMatrix);
        }

        public SKColorFilter ToColorFilter() => ToColorFilter(null, null);
        public SKColorFilter ToColorFilter(SKRuntimeEffectUniforms uniforms) => ToColorFilter(uniforms, null);
        public SKColorFilter ToColorFilter(SKRuntimeEffectUniforms uniforms, SKRuntimeEffectChildren children)
        {
            if (Kind != "colorfilter") throw new InvalidOperationException("This effect is not a color filter.");
            return SKColorFilter.Runtime(this, Data(uniforms));
        }

        public SKBlender ToBlender() => ToBlender(null, null);
        public SKBlender ToBlender(SKRuntimeEffectUniforms uniforms) => ToBlender(uniforms, null);
        public SKBlender ToBlender(SKRuntimeEffectUniforms uniforms, SKRuntimeEffectChildren children)
        {
            if (Kind != "blender") throw new InvalidOperationException("This effect is not a blender.");
            return SKBlender.Runtime(this, Data(uniforms));
        }
    }

    /// <summary>A uniform value: floats in the order SkSL lays them out
    /// (matrices column by column, colours as RGBA 0..1).</summary>
    public readonly struct SKRuntimeEffectUniform
    {
        internal readonly float[] Floats;
        SKRuntimeEffectUniform(float[] f) { Floats = f; }
        public static SKRuntimeEffectUniform Empty => default;
        public bool IsEmpty => Floats == null;
        public int Size => (Floats?.Length ?? 0) * 4;

        public static implicit operator SKRuntimeEffectUniform(float value) => new SKRuntimeEffectUniform(new[] { value });
        public static implicit operator SKRuntimeEffectUniform(int value) => new SKRuntimeEffectUniform(new float[] { value });
        public static implicit operator SKRuntimeEffectUniform(float[] value) => new SKRuntimeEffectUniform((float[])value?.Clone());
        public static implicit operator SKRuntimeEffectUniform(int[] value)
        {
            if (value == null) return default;
            float[] f = new float[value.Length];
            for (int i = 0; i < f.Length; i++) f[i] = value[i];
            return new SKRuntimeEffectUniform(f);
        }
        public static implicit operator SKRuntimeEffectUniform(float[][] value)
        {
            if (value == null) return default;
            List<float> f = new List<float>();
            foreach (float[] a in value) f.AddRange(a);
            return new SKRuntimeEffectUniform(f.ToArray());
        }
        public static implicit operator SKRuntimeEffectUniform(SKPoint value) => new SKRuntimeEffectUniform(new[] { value.X, value.Y });
        public static implicit operator SKRuntimeEffectUniform(SKPointI value) => new SKRuntimeEffectUniform(new float[] { value.X, value.Y });
        public static implicit operator SKRuntimeEffectUniform(SKPoint3 value) => new SKRuntimeEffectUniform(new[] { value.X, value.Y, value.Z });
        public static implicit operator SKRuntimeEffectUniform(SKSize value) => new SKRuntimeEffectUniform(new[] { value.Width, value.Height });
        public static implicit operator SKRuntimeEffectUniform(SKSizeI value) => new SKRuntimeEffectUniform(new float[] { value.Width, value.Height });
        public static implicit operator SKRuntimeEffectUniform(SKColor value) => new SKRuntimeEffectUniform(new[] { value.Red / 255f, value.Green / 255f, value.Blue / 255f, value.Alpha / 255f });
        public static implicit operator SKRuntimeEffectUniform(SKColorF value) => new SKRuntimeEffectUniform(new[] { value.Red, value.Green, value.Blue, value.Alpha });
        public void WriteTo(Span<byte> data)
        {
            if (Floats == null) return;
            for (int i = 0; i < Floats.Length && (i + 1) * 4 <= data.Length; i++)
                BitConverter.TryWriteBytes(data.Slice(i * 4), Floats[i]);
        }
        public static implicit operator SKRuntimeEffectUniform(Span<float> value) => value.ToArray();
        public static implicit operator SKRuntimeEffectUniform(ReadOnlySpan<float> value) => value.ToArray();
        public static implicit operator SKRuntimeEffectUniform(Span<int> value) => value.ToArray();
        public static implicit operator SKRuntimeEffectUniform(ReadOnlySpan<int> value) => value.ToArray();
        public static implicit operator SKRuntimeEffectUniform(SKMatrix value) => new SKRuntimeEffectUniform(new[]
        {
            value.ScaleX, value.SkewY, value.Persp0,
            value.SkewX, value.ScaleY, value.Persp1,
            value.TransX, value.TransY, value.Persp2,
        });
    }

    public class SKRuntimeEffectUniforms : IEnumerable<string>, IDisposable
    {
        readonly SKRuntimeEffect effect;
        readonly float[] data;

        public SKRuntimeEffectUniforms(SKRuntimeEffect effect)
        {
            this.effect = effect ?? throw new ArgumentNullException(nameof(effect));
            data = new float[Math.Max(0, effect.UniformSize / 4)];
        }

        public IReadOnlyList<string> Names => effect.Uniforms;
        public int Count => effect.Uniforms.Count;
        public bool Contains(string name) { foreach (string n in effect.Uniforms) if (n == name) return true; return false; }

        public SKRuntimeEffectUniform this[string name]
        {
            get
            {
                foreach (var u in effect.Layout)
                    if (u.Name == name)
                    {
                        float[] f = new float[u.Count];
                        Array.Copy(data, u.Offset, f, 0, u.Count);
                        return f;
                    }
                throw new ArgumentOutOfRangeException(nameof(name), "Variable was not found: " + name);
            }
            set => Add(name, value);
        }

        public void Add(string name, SKRuntimeEffectUniform value)
        {
            int k = -1;
            for (int i = 0; i < effect.Layout.Count; i++) if (effect.Layout[i].Name == name) k = i;
            if (k < 0) throw new ArgumentOutOfRangeException(nameof(name), "Variable was not found: " + name);
            var u = effect.Layout[k];
            float[] f = value.Floats ?? new float[0];
            if (f.Length != u.Count && !(f.Length == 4 && u.Count == 3) && !(f.Length == 9 && u.Count == 4))
                throw new ArgumentException($"Value size ({f.Length * 4}) does not match uniform size ({u.Count * 4}).", nameof(value));
            if (f.Length == 9 && u.Count == 4)
                f = new[] { f[0], f[1], f[3], f[4] }; // a 3x3 matrix into a float2x2: the upper-left part
            for (int i = 0; i < u.Count; i++) data[u.Offset + i] = i < f.Length ? f[i] : 0;
        }

        public void Reset() => Array.Clear(data, 0, data.Length);
        public int Size => data.Length * 4;
        public void Dispose() { }
        internal float[] Values() => (float[])data.Clone();

        public SKData ToData()
        {
            byte[] b = new byte[data.Length * 4];
            Buffer.BlockCopy(data, 0, b, 0, b.Length);
            return SKData.CreateCopy(b);
        }

        public IEnumerator<string> GetEnumerator() => effect.Uniforms.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public readonly struct SKRuntimeEffectChild
    {
        public SKRuntimeEffectChild(SKShader shader) { Value = shader; }
        public SKRuntimeEffectChild(SKColorFilter colorFilter) { Value = colorFilter; }
        public SKRuntimeEffectChild(SKBlender blender) { Value = blender; }
        public SKObject Value { get; }
        public SKShader Shader => Value as SKShader;
        public SKColorFilter ColorFilter => Value as SKColorFilter;
        public SKBlender Blender => Value as SKBlender;
        public static implicit operator SKRuntimeEffectChild(SKShader shader) => new SKRuntimeEffectChild(shader);
        public static implicit operator SKRuntimeEffectChild(SKColorFilter colorFilter) => new SKRuntimeEffectChild(colorFilter);
        public static implicit operator SKRuntimeEffectChild(SKBlender blender) => new SKRuntimeEffectChild(blender);
    }

    public class SKRuntimeEffectChildren : IEnumerable<string>, IDisposable
    {
        readonly SKRuntimeEffect effect;
        readonly SKShader[] values;

        public SKRuntimeEffectChildren(SKRuntimeEffect effect)
        {
            this.effect = effect ?? throw new ArgumentNullException(nameof(effect));
            values = new SKShader[effect.Children.Count];
        }

        public IReadOnlyList<string> Names => effect.Children;
        public int Count => effect.Children.Count;
        public bool Contains(string name) => IndexOf(name) >= 0;
        int IndexOf(string name)
        {
            for (int i = 0; i < effect.Children.Count; i++) if (effect.Children[i] == name) return i;
            return -1;
        }

        public SKRuntimeEffectChild? this[string name]
        {
            set => Add(name, value);
        }

        public void Add(string name, SKRuntimeEffectChild? value)
        {
            int k = IndexOf(name);
            if (k < 0) throw new ArgumentOutOfRangeException(nameof(name), "Variable was not found: " + name);
            if (value.HasValue && value.Value.Value != null && value.Value.Shader == null) throw new NotSupportedException("Only shader children are supported.");
            values[k] = value?.Shader;
        }
        public void Dispose() { }
        public void Reset() => Array.Clear(values, 0, values.Length);
        internal SKShader Get(int i) => values[i];
        public SKObject[] ToArray() => (SKObject[])values.Clone();

        public IEnumerator<string> GetEnumerator() => effect.Children.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class SKRuntimeEffectBuilder : IDisposable
    {
        public void Dispose() { }
        protected SKRuntimeEffectBuilder(SKRuntimeEffect effect)
        {
            Effect = effect ?? throw new ArgumentNullException(nameof(effect));
            Uniforms = new SKRuntimeEffectUniforms(effect);
            Children = new SKRuntimeEffectChildren(effect);
        }
        public SKRuntimeEffect Effect { get; }
        public SKRuntimeEffectUniforms Uniforms { get; }
        public SKRuntimeEffectChildren Children { get; }
    }

    public class SKRuntimeShaderBuilder : SKRuntimeEffectBuilder
    {
        public SKRuntimeShaderBuilder(SKRuntimeEffect effect) : base(effect) { }
        public SKShader Build() => Effect.ToShader(Uniforms, Children);
        public SKShader Build(SKMatrix localMatrix) => Effect.ToShader(Uniforms, Children, localMatrix);
    }

    public class SKRuntimeColorFilterBuilder : SKRuntimeEffectBuilder
    {
        public SKRuntimeColorFilterBuilder(SKRuntimeEffect effect) : base(effect) { }
        public SKColorFilter Build() => Effect.ToColorFilter(Uniforms, Children);
    }

    public class SKRuntimeBlenderBuilder : SKRuntimeEffectBuilder
    {
        public SKRuntimeBlenderBuilder(SKRuntimeEffect effect) : base(effect) { }
        public SKBlender Build() => Effect.ToBlender(Uniforms, Children);
    }
}
