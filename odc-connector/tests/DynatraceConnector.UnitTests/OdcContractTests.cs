using System.Reflection;
using OutSystems.ExternalLibraries.SDK;
using Xunit;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    /// <summary>
    /// Checks the rules ODC enforces on an External Logic library (see the outsystems-custom-code skill),
    /// by reflection over the library assembly, so a violation fails here and not at upload.
    /// </summary>
    public class OdcContractTests
    {
        private static readonly Assembly Lib = typeof(IDynatraceConnector).Assembly;

        private static readonly HashSet<Type> Scalars = new()
        {
            typeof(string), typeof(int), typeof(long), typeof(bool), typeof(decimal),
            typeof(float), typeof(double), typeof(DateTime), typeof(byte[]),
        };

        private static Type Interface => Lib.GetExportedTypes().Single(t => t.IsInterface && t.GetCustomAttribute<OSInterfaceAttribute>() != null);

        private static IEnumerable<MethodInfo> Actions => Interface.GetMethods();

        private static bool IsOsStructure(Type t) =>
            t.IsValueType && !t.IsEnum && t.GetCustomAttribute<OSStructureAttribute>() != null;

        private static bool IsEnumerableOf(Type t, out Type element)
        {
            element = typeof(void);
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                element = t.GetGenericArguments()[0];
                return true;
            }
            return false;
        }

        /// <summary>A type usable as a (non-optional) parameter, return value or structure field.</summary>
        private static bool IsSupported(Type t)
        {
            if (Scalars.Contains(t) || IsOsStructure(t)) return true;
            return IsEnumerableOf(t, out var e) && (Scalars.Contains(e) || IsOsStructure(e));
        }

        private static string Describe(MethodInfo m) => $"{m.DeclaringType!.Name}.{m.Name}";

        [Fact]
        public void Exactly_one_OSInterface_with_name_description_and_icon()
        {
            var ifaces = Lib.GetTypes().Where(t => t.GetCustomAttribute<OSInterfaceAttribute>() != null).ToList();
            var only = Assert.Single(ifaces);
            Assert.True(only.IsInterface && only.IsPublic, "the [OSInterface] type must be a public interface");
            var a = only.GetCustomAttribute<OSInterfaceAttribute>()!;
            Assert.False(string.IsNullOrWhiteSpace(a.Name));
            Assert.False(string.IsNullOrWhiteSpace(a.Description));
            Assert.False(string.IsNullOrWhiteSpace(a.IconResourceName));
        }

        [Fact]
        public void IconResourceName_resolves_to_an_embedded_256px_png()
        {
            var name = Interface.GetCustomAttribute<OSInterfaceAttribute>()!.IconResourceName!;
            Assert.Contains(name, Lib.GetManifestResourceNames());
            Assert.Equal("OutSystemsDynatrace.Connector.Resources.icon.png", name);
            using var s = Lib.GetManifestResourceStream(name)!;
            var head = new byte[24];
            Assert.Equal(24, s.Read(head, 0, 24));
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head[..8]);
            int width = (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
            int height = (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23];
            Assert.Equal(256, width);
            Assert.Equal(256, height);
            Assert.True(s.Length < 100_000, "icon should stay small");
        }

        [Fact]
        public void Every_method_has_an_OSAction_with_a_description()
        {
            Assert.NotEmpty(Actions);
            foreach (var m in Actions)
            {
                var a = m.GetCustomAttribute<OSActionAttribute>();
                Assert.True(a != null, $"{Describe(m)} lacks [OSAction]");
                Assert.False(string.IsNullOrWhiteSpace(a!.Description), $"{Describe(m)} has no Description");
            }
        }

        [Fact]
        public void Interface_has_methods_only_and_unique_names()
        {
            Assert.Empty(Interface.GetProperties());
            Assert.Empty(Interface.GetEvents());
            var names = Actions.Select(m => m.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }

        [Fact]
        public void No_Task_and_no_generic_return_other_than_IEnumerable()
        {
            foreach (var m in Actions)
            {
                var r = m.ReturnType;
                Assert.False(typeof(Task).IsAssignableFrom(r), $"{Describe(m)} returns a Task");
                if (r == typeof(void)) continue;
                if (r.IsGenericType) Assert.True(IsEnumerableOf(r, out _), $"{Describe(m)} returns generic {r}");
                Assert.True(IsSupported(r), $"{Describe(m)} returns unsupported type {r}");
                Assert.Null(Nullable.GetUnderlyingType(r));
            }
        }

        [Fact]
        public void All_parameter_types_are_supported()
        {
            foreach (var m in Actions)
                foreach (var p in m.GetParameters())
                {
                    var t = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
                    var under = Nullable.GetUnderlyingType(t);
                    if (under != null)
                    {
                        // Nullable value types are only valid as the optional form.
                        Assert.False(p.IsOut, $"{Describe(m)}.{p.Name}: out parameter cannot be nullable");
                        Assert.True(IsSupported(under), $"{Describe(m)}.{p.Name}: unsupported {t}");
                        continue;
                    }
                    Assert.True(IsSupported(t), $"{Describe(m)}.{p.Name}: unsupported type {t}");
                }
        }

        [Fact]
        public void No_ref_parameters_and_out_parameters_are_not_optional()
        {
            foreach (var m in Actions)
                foreach (var p in m.GetParameters().Where(p => p.ParameterType.IsByRef))
                {
                    Assert.True(p.IsOut, $"{Describe(m)}.{p.Name}: ref parameters are not supported, use out");
                    Assert.False(p.HasDefaultValue || p.IsOptional, $"{Describe(m)}.{p.Name}: out parameter cannot be optional");
                }
        }

        [Fact]
        public void Optional_parameters_are_nullable_and_default_to_null_in_interface_and_implementation()
        {
            var impl = ImplementationType();
            var map = impl.GetInterfaceMap(Interface);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var im = map.InterfaceMethods[i];
                var cm = map.TargetMethods[i];
                var ip = im.GetParameters();
                var cp = cm.GetParameters();
                Assert.Equal(ip.Length, cp.Length);
                for (int k = 0; k < ip.Length; k++)
                {
                    foreach (var (p, where) in new[] { (ip[k], "interface"), (cp[k], "implementation") })
                    {
                        bool nullableValueType = Nullable.GetUnderlyingType(p.ParameterType) != null;
                        if (p.HasDefaultValue)
                        {
                            Assert.Null(p.DefaultValue);
                            Assert.True(nullableValueType || !p.ParameterType.IsValueType,
                                $"{where} {Describe(im)}.{p.Name}: optional parameter must be nullable");
                        }
                        if (nullableValueType)
                            Assert.True(p.HasDefaultValue && p.DefaultValue == null,
                                $"{where} {Describe(im)}.{p.Name}: nullable value type must default to null");
                    }
                    Assert.Equal(ip[k].HasDefaultValue, cp[k].HasDefaultValue);
                }
            }
        }

        [Fact]
        public void Every_OSStructure_is_a_public_struct_with_documented_supported_fields()
        {
            var structures = Lib.GetExportedTypes().Where(t => t.GetCustomAttribute<OSStructureAttribute>() != null).ToList();
            Assert.NotEmpty(structures);
            foreach (var t in structures)
            {
                Assert.True(t.IsValueType && !t.IsEnum, $"{t.Name} must be a struct");
                Assert.False(string.IsNullOrWhiteSpace(t.GetCustomAttribute<OSStructureAttribute>()!.Description), $"{t.Name} has no Description");
                Assert.Empty(t.GetFields(BindingFlags.Public | BindingFlags.Instance));
                var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                Assert.NotEmpty(props);
                foreach (var p in props)
                {
                    var f = p.GetCustomAttribute<OSStructureFieldAttribute>();
                    Assert.True(f != null, $"{t.Name}.{p.Name} lacks [OSStructureField]");
                    Assert.False(string.IsNullOrWhiteSpace(f!.Description), $"{t.Name}.{p.Name} has no Description");
                    Assert.Null(Nullable.GetUnderlyingType(p.PropertyType));
                    Assert.True(IsSupported(p.PropertyType), $"{t.Name}.{p.Name}: unsupported type {p.PropertyType}");
                }
            }
        }

        [Fact]
        public void Every_struct_used_by_an_action_is_an_OSStructure()
        {
            foreach (var m in Actions)
            {
                var types = m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType);
                foreach (var raw in types)
                {
                    var t = raw.IsByRef ? raw.GetElementType()! : raw;
                    t = Nullable.GetUnderlyingType(t) ?? t;
                    if (IsEnumerableOf(t, out var e)) t = e;
                    if (t.IsValueType && !t.IsPrimitive && t != typeof(decimal) && t != typeof(DateTime) && t != typeof(void))
                        Assert.True(IsOsStructure(t), $"{Describe(m)} uses {t.Name} which is not an [OSStructure]");
                }
            }
        }

        [Fact]
        public void Implementing_class_is_public_in_the_same_assembly_and_has_a_usable_constructor()
        {
            var impl = ImplementationType();
            Assert.Same(Lib, impl.Assembly);
            Assert.True(impl.IsPublic && !impl.IsAbstract);
            // ODC constructs the class with no arguments, or with an ILogger.
            Assert.Contains(impl.GetConstructors(), c =>
            {
                var ps = c.GetParameters();
                return ps.Length == 0 || (ps.Length == 1 && ps[0].ParameterType.FullName == "Microsoft.Extensions.Logging.ILogger");
            });
        }

        [Fact]
        public void No_public_member_outside_the_rules()
        {
            // Public types in the library namespace: the interface, the structures and the implementation.
            // (Generated protobuf classes live in other namespaces and are not exposed to ODC.)
            var own = Lib.GetExportedTypes().Where(t => t.Namespace == "OutSystemsDynatrace.Connector").ToList();
            var impl = ImplementationType();
            foreach (var t in own)
            {
                Assert.True(t == impl || t.IsInterface || IsOsStructure(t),
                    $"public type {t.Name} is neither the interface, the implementation nor an [OSStructure]");
            }

            // Public methods of the implementation must be interface members (or hidden with [OSIgnore]).
            var map = impl.GetInterfaceMap(Interface);
            foreach (var m in impl.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m.IsSpecialName) continue;
                bool isInterfaceImpl = map.TargetMethods.Contains(m);
                Assert.True(isInterfaceImpl || m.GetCustomAttribute<OSIgnore>() != null,
                    $"public method {Describe(m)} is not part of the interface; make it internal or add [OSIgnore]");
            }
            Assert.DoesNotContain(impl.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
                p => p.GetCustomAttribute<OSIgnore>() == null);
            Assert.Empty(impl.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));

            // Structure members are covered by the structure test; the interface by the parameter and return tests.
            foreach (var m in Actions.Concat(map.TargetMethods))
            {
                Assert.True(m.ReturnType == typeof(void) || IsSupported(m.ReturnType), $"{Describe(m)} returns {m.ReturnType}");
                foreach (var p in m.GetParameters())
                {
                    var t = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
                    t = Nullable.GetUnderlyingType(t) ?? t;
                    Assert.True(IsSupported(t), $"{Describe(m)}.{p.Name}: {t}");
                }
            }
        }

        private static Type ImplementationType()
        {
            var impls = Lib.GetTypes().Where(t => t.IsClass && !t.IsAbstract && Interface.IsAssignableFrom(t)).ToList();
            return Assert.Single(impls);
        }
    }
}
