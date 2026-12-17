using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Fuse.Preview;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;
using Uno.UX;
using Uno.UX.Markup.Reflection;
using Xunit;
using Lambda = Outracks.Simulator.Bytecode.Lambda;

namespace FusePreview.Tests
{
	public class DetachedDataTypeProviderTests
	{
		[Fact]
		public void SnapshotPreservesAllMetadataAndLookupSemantics()
		{
			var source = BuildRichFakeProvider();
			var detached = DetachedDataTypeProvider.Snapshot(source);

			// Exact type count and order
			var srcTypes = source.DataTypes.ToList();
			var detTypes = detached.DataTypes.ToList();
			Assert.Equal(srcTypes.Count, detTypes.Count);
			for (int i = 0; i < srcTypes.Count; i++)
			{
				Assert.Equal(srcTypes[i].FullName, detTypes[i].FullName);
				Assert.Equal(srcTypes[i].QualifiedName, detTypes[i].QualifiedName);
				Assert.NotSame(srcTypes[i], detTypes[i]);
			}

			// Name, generic alias, value binding alias (including null -> "Data"), attached property lookups
			var visual = detached.TryGetTypeByName("Fuse.Visual");
			var panel = detached.TryGetTypeByName("Fuse.Controls.Panel");
			var iNode = detached.TryGetTypeByName("Fuse.INode");
			var iBase = detached.TryGetTypeByName("Fuse.IBase");
			var str = detached.TryGetTypeByName("Uno.String");
			var align = detached.TryGetTypeByName("Fuse.Elements.Alignment");
			var binding = detached.TryGetTypeByName("Fuse.Reactive.DataBinding");
			var generic = detached.TryGetTypeByName("Fuse.Triggers.WhileValue");

			Assert.NotNull(visual);
			Assert.NotNull(panel);
			Assert.Same(panel, detached.DataTypes.Single(t => t.FullName == "Fuse.Controls.Panel"));
			Assert.Same(panel, panel.ActualIDataTypeImpl);
			Assert.Null(detached.TryGetTypeByName("No.Such.Type"));
			Assert.Null(detached.TryGetTypeByName(null));

			Assert.Same(generic, detached.GetTypeByGenericAlias("WhileValue"));
			Assert.Null(detached.GetTypeByGenericAlias("Unknown"));
			Assert.Null(detached.GetTypeByGenericAlias(null));

			Assert.Same(binding, detached.GetTypeByValueBindingAlias("Data"));
			Assert.Same(binding, detached.GetTypeByValueBindingAlias(null));
			Assert.Null(detached.GetTypeByValueBindingAlias("Other"));

			Assert.Same(str, detached.GetAttachedPropertyTypeByName("Grid.Row"));
			Assert.Same(str, detached.GetAttachedPropertyTypeByName("Row"));
			Assert.Null(detached.GetAttachedPropertyTypeByName("Missing.Prop"));
			Assert.Null(detached.GetAttachedPropertyTypeByName(null));

			// Scalar flags, metadata (preserving null vs non-null), bootstrapper, ContentMode
			Assert.True(str.IsString);
			Assert.True(align.IsValueType);
			Assert.False(panel.IsValueType);
			Assert.Equal(ContentMode.Template, panel.ContentMode);
			Assert.Equal("SetImplicit", panel.ImplicitPropertySetter);
			Assert.True(panel.IsFreestanding);
			Assert.Equal(new[] { "Fuse.Visual.Meta" }, panel.Metadata.ToArray());
			Assert.Null(str.Metadata);
			Assert.Equal(new[] { "Fuse.Controls.Panel" }, visual.UXTestBootstrapperFor.ToArray());
			Assert.Same(visual, panel.UXTestBootstrapper);
			Assert.Equal("WhileValue", generic.AutoGenericInfo.Alias);
			Assert.Equal("Value", generic.AutoGenericInfo.ArgumentProperty);
			Assert.NotSame(source.TryGetTypeByName("Fuse.Triggers.WhileValue").AutoGenericInfo, generic.AutoGenericInfo);
			Assert.Equal("Data", binding.ValueBindingInfo.Alias);
			Assert.Equal("Target", binding.ValueBindingInfo.TargetProperty);
			Assert.Equal("Key", binding.ValueBindingInfo.ArgumentProperty);
			Assert.NotSame(source.TryGetTypeByName("Fuse.Reactive.DataBinding").ValueBindingInfo, binding.ValueBindingInfo);

			var theme = detached.TryGetTypeByName("Fuse.Theme");
			Assert.NotNull(theme);
			Assert.Equal("fnName", theme.UXFunctionName);
			Assert.Equal("!", theme.UXUnaryOperatorName);
			Assert.True(theme.IsGlobalModule);

			// Enum preservation
			var detachedEnum = Assert.IsAssignableFrom<IEnum>(align);
			var literals = detachedEnum.Literals.ToList();
			Assert.Equal(2, literals.Count);
			Assert.Equal("Left", literals[0].Name);
			Assert.Equal(1, literals[0].Value);
			Assert.Equal("Right", literals[1].Name);
			Assert.Equal(2, literals[1].Value);

			// Inheritance and interface compatibility
			Assert.True(panel.Implements(panel));
			Assert.True(panel.Implements(visual));
			Assert.True(panel.Implements(iNode));
			Assert.True(panel.Implements(iBase));
			Assert.False(visual.Implements(panel));
			Assert.False(str.Implements(iNode));
			Assert.False(panel.Implements(null));

			// Properties: ConstructorArgument, Mutable, Attached (including write-only throwing GetMethodName), List
			var props = panel.Properties.ToList();
			var ctorArg = Assert.IsAssignableFrom<IConstructorArgument>(props.Single(p => p.Name == "Arg"));
			Assert.True(ctorArg.IsConstructorArgument);
			Assert.Equal("defaultVal", ctorArg.DefaultValue);
			Assert.Equal(0, ctorArg.UXArgumentIndex);
			Assert.Equal(IdentifierScope.Names, ctorArg.UXIdentifierScope);
			Assert.True(ctorArg.IsUXNameProperty);
			Assert.True(ctorArg.IsUXVerbatim);
			Assert.Same(str, ctorArg.DataType);
			Assert.Same(panel, ctorArg.DeclaringType);

			var childrenProp = Assert.IsAssignableFrom<IMutableProperty>(props.Single(p => p.Name == "Children"));
			Assert.Equal(PropertyType.List, childrenProp.PropertyType);
			Assert.Equal(AutoBindingType.Primary, childrenProp.AutoBindingType);
			Assert.Same(visual, childrenProp.ListItemType);
			Assert.Equal("SetChildren", childrenProp.OriginSetterName);
			Assert.True(childrenProp.Accepts(panel));
			Assert.True(childrenProp.Accepts(visual));
			Assert.False(childrenProp.Accepts(str));

			var attachedProp = Assert.IsAssignableFrom<IAttachedProperty>(props.Single(p => p.Name == "Grid.Row"));
			Assert.Same(visual, attachedProp.OwnerType);
			Assert.Equal("SetRow", attachedProp.SetMethodName);
			Assert.Null(attachedProp.GetMethodName); // source threw NullReferenceException on write-only attached property
			Assert.True(attachedProp.CanSet);
			Assert.False(attachedProp.CanGet);
			Assert.True(attachedProp.Accepts(str));
			Assert.False(attachedProp.Accepts(panel));

			var delegateProp = props.Single(p => p.Name == "Handler");
			Assert.Equal(PropertyType.Delegate, delegateProp.PropertyType);
			Assert.Throws<Exception>(() => delegateProp.Accepts(str));

			// Shared immutable property/event interning across subclasses
			var visualAttached = visual.Properties.Single(p => p.Name == "Grid.Row");
			Assert.Same(visualAttached, attachedProp);

			// Events: Regular and Attached
			var events = panel.Events.ToList();
			var regular = Assert.IsAssignableFrom<IRegularEvent>(events.Single(e => e.Name == "Placed"));
			Assert.Equal("Fuse.PlacedHandler", regular.DelegateName);
			Assert.Equal("void", regular.DelegateReturnType);
			Assert.Equal(new[] { "object", "Fuse.PlacedArgs" }, regular.DelegateParameterTypes);

			var attachedEvt = Assert.IsAssignableFrom<IAttachedEvent>(events.Single(e => e.Name == "Clicked"));
			Assert.Same(visual, attachedEvt.DeclaringType);
			Assert.Equal("AddHandler", attachedEvt.AddMethodName);
			Assert.Equal("RemoveHandler", attachedEvt.RemoveMethodName);
			Assert.Null(attachedEvt.DelegateParameterTypes);

			// Global resources
			var resource = Assert.Single(theme.GlobalResources);
			Assert.Equal("Fuse.Theme.Default", resource.FullPath);
			Assert.Equal("DefaultPanel", resource.GlobalSymbol);
			Assert.Same(panel, resource.DataType);
		}

		[Fact]
		public void AcceptsAndImplementsWorkWithGhostDataTypes()
		{
			var detached = DetachedDataTypeProvider.Snapshot(BuildRichFakeProvider());
			var factory = new GhostCompilerFactory(detached);

			var ux = new UxFileContents
			{
				Path = "MyPanel.ux",
				Contents = "<Fuse.Controls.Panel ux:Class=\"MyPanel\" />",
			};
			var ghostCompiler = factory.CreateGhostCompiler(ImmutableList.Create(ux));

			var myPanel = ghostCompiler.TryGetTypeByName("MyPanel");
			var visual = detached.TryGetTypeByName("Fuse.Visual");
			var panel = detached.TryGetTypeByName("Fuse.Controls.Panel");
			var childrenProp = panel.Properties.Single(p => p.Name == "Children");

			Assert.NotNull(myPanel);
			Assert.True(myPanel.Implements(visual));
			Assert.True(childrenProp.Accepts(myPanel));
		}

		[Fact]
		public void SnapshotHandlesThrowingGettersOnNonGenericAndNonListTypes()
		{
			var str = new FakeDataType("Uno.String", null)
			{
				IsString = true,
				ThrowOnGenericParameterCount = true,
			};
			var throwingProp = new FakeProperty
			{
				Name = "BrokenList",
				DeclaringType = str,
				DataType = str,
				PropertyType = PropertyType.Atomic,
				ThrowOnListItemType = true,
			};
			str.PropertiesList.Add(throwingProp);

			var provider = new FakeProvider(new IDataType[] { str }, Array.Empty<FakeAttachedProperty>(), null);
			var detached = DetachedDataTypeProvider.Snapshot(provider);

			var detachedStr = detached.TryGetTypeByName("Uno.String");
			Assert.NotNull(detachedStr);
			Assert.Equal(0, detachedStr.GenericParameterCount);
			var prop = Assert.Single(detachedStr.Properties);
			Assert.Same(detachedStr, prop.ListItemType);
		}

		[Fact]
		public void UxCompilerProducesIdenticalBytecodeAgainstDetachedProvider()
		{
			var str = new FakeDataType("string", null, qualifiedName: "Uno.String") { IsString = true };
			var float4Type = new FakeDataType("float4", null) { IsValueType = true };
			var templateType = new FakeDataType("Uno.UX.Template", null);
			var fileSourceType = new FakeDataType("Uno.UX.FileSource", null);
			var visual = new FakeDataType("Fuse.Visual", null);
			var visualList = new FakeDataType("Uno.Collections.IList<Fuse.Visual>", null);
			var app = new FakeDataType("Fuse.App", null, implements: new[] { visual });
			var panel = new FakeDataType("Fuse.Controls.Panel", null, implements: new[] { visual });

			var childrenProp = new FakeMutableProperty
			{
				Name = "Children",
				DeclaringType = visual,
				DataType = visualList,
				ListItemType = visual,
				PropertyType = PropertyType.List,
				AutoBindingType = AutoBindingType.Primary,
				CanGet = true,
			};
			visual.PropertiesList.Add(childrenProp);
			app.PropertiesList.Add(childrenProp);
			panel.PropertiesList.Add(childrenProp);
			panel.PropertiesList.Add(new FakeMutableProperty
			{
				Name = "Title",
				DeclaringType = panel,
				DataType = str,
				ListItemType = str,
				PropertyType = PropertyType.Atomic,
				CanGet = true,
				CanSet = true,
			});

			var source = new FakeProvider(
				new IDataType[] { str, float4Type, templateType, fileSourceType, visualList, visual, app, panel },
				Array.Empty<FakeAttachedProperty>(),
				null);
			var detached = DetachedDataTypeProvider.Snapshot(source);

			var dir = TempDir.Create();
			var projectPath = Path.Combine(dir, "Test.unoproj");
			var files = ImmutableList.Create(new UxFileContents
			{
				Path = Path.Combine(dir, "MainView.ux"),
				Contents = "<App><Fuse.Controls.Panel Title=\"hello\"><Fuse.Controls.Panel Title=\"child\" /></Fuse.Controls.Panel></App>",
			});

			using var compiler = new UxCompiler();
			var srcIssues = new List<BuildIssueDetected>();
			var detIssues = new List<BuildIssueDetected>();

			var srcBytecode = compiler.Compile(new ProjectBuild(projectPath, source), files, srcIssues);
			var detBytecode = compiler.Compile(new ProjectBuild(projectPath, detached), files, detIssues);

			Assert.Empty(srcIssues);
			Assert.Empty(detIssues);
			Assert.True(srcBytecode.HasValue);
			Assert.True(detBytecode.HasValue);
			Assert.Equal(Serialize(srcBytecode.Value.Reify), Serialize(detBytecode.Value.Reify));
		}

		static byte[] Serialize(Lambda reify)
		{
			using var ms = new MemoryStream();
			using var bw = new BinaryWriter(ms);
			Lambda.Write(reify, bw);
			return ms.ToArray();
		}

		[Fact]
		public void SourceProviderIsGarbageCollectedAfterSnapshot()
		{
			var (detached, sourceRef, payloadRef) = CreateSnapshotAndDropSource();

			for (int i = 0; i < 3 && (sourceRef.IsAlive || payloadRef.IsAlive); i++)
			{
				GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
				GC.WaitForPendingFinalizers();
			}

			Assert.False(sourceRef.IsAlive);
			Assert.False(payloadRef.IsAlive);

			// Detached provider remains fully functional after the source is collected.
			var panel = detached.TryGetTypeByName("Fuse.Controls.Panel");
			var visual = detached.TryGetTypeByName("Fuse.Visual");
			var str = detached.TryGetTypeByName("Uno.String");
			Assert.NotNull(panel);
			Assert.True(panel.Implements(visual));
			Assert.True(panel.Properties.Single(p => p.Name == "Children").Accepts(panel));
			Assert.Same(str, detached.GetAttachedPropertyTypeByName("Row"));
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		static (DetachedDataTypeProvider Detached, WeakReference SourceRef, WeakReference PayloadRef) CreateSnapshotAndDropSource()
		{
			var payload = new byte[4 * 1024 * 1024];
			var source = BuildRichFakeProvider(payload);
			var detached = DetachedDataTypeProvider.Snapshot(source);
			return (detached, new WeakReference(source), new WeakReference(payload));
		}

		static FakeProvider BuildRichFakeProvider(byte[] pinnedCompilerPayload = null)
		{
			var iBase = new FakeDataType("Fuse.IBase", pinnedCompilerPayload);
			var iNode = new FakeDataType("Fuse.INode", pinnedCompilerPayload, implements: new[] { iBase });
			var str = new FakeDataType("Uno.String", pinnedCompilerPayload) { IsString = true };
			var float4Type = new FakeDataType("float4", pinnedCompilerPayload) { IsValueType = true };
			var templateType = new FakeDataType("Uno.UX.Template", pinnedCompilerPayload);
			var fileSourceType = new FakeDataType("Uno.UX.FileSource", pinnedCompilerPayload);
			var visualList = new FakeDataType("Uno.Collections.IList<Fuse.Visual>", pinnedCompilerPayload);
			var delegateType = new FakeDataType("Uno.Action", pinnedCompilerPayload);
			var align = new FakeEnum("Fuse.Elements.Alignment", pinnedCompilerPayload, new[]
			{
				new Literal("Left", 1),
				new Literal("Right", 2),
			})
			{
				IsValueType = true,
			};

			var visual = new FakeDataType("Fuse.Visual", pinnedCompilerPayload, implements: new[] { iNode, iBase })
			{
				UXTestBootstrapperFor = new[] { "Fuse.Controls.Panel" },
			};
			var panel = new FakeDataType("Fuse.Controls.Panel", pinnedCompilerPayload, implements: new[] { visual, iNode, iBase })
			{
				IsFreestanding = true,
				HasUXConstructor = true,
				ContentMode = ContentMode.Template,
				ImplicitPropertySetter = "SetImplicit",
				Metadata = new[] { "Fuse.Visual.Meta" },
				UXTestBootstrapper = visual,
			};
			var binding = new FakeDataType("Fuse.Reactive.DataBinding", pinnedCompilerPayload)
			{
				ValueBindingInfo = new ValueBindingInfo("Data", "Target", "Key"),
			};
			var generic = new FakeDataType("Fuse.Triggers.WhileValue", pinnedCompilerPayload)
			{
				IsGenericParametrization = false,
				GenericParameterCount = 1,
				AutoGenericInfo = new AutoGenericInfo("WhileValue", "Value"),
			};

			var attachedRow = new FakeAttachedProperty
			{
				Name = "Grid.Row",
				DeclaringType = visual,
				OwnerType = visual,
				DataType = str,
				ListItemType = str,
				PropertyType = PropertyType.Atomic,
				CanSet = true,
				CanGet = false,
				SetMethodName = "SetRow",
				ThrowOnGetMethodName = true,
			};

			var children = new FakeMutableProperty
			{
				Name = "Children",
				DeclaringType = visual,
				DataType = visualList,
				ListItemType = visual,
				PropertyType = PropertyType.List,
				AutoBindingType = AutoBindingType.Primary,
				OriginSetterName = "SetChildren",
				CanGet = true,
				CanSet = false,
			};

			var ctorArg = new FakeConstructorArgument
			{
				Name = "Arg",
				DeclaringType = panel,
				DataType = str,
				ListItemType = str,
				PropertyType = PropertyType.Atomic,
				IsConstructorArgument = true,
				DefaultValue = "defaultVal",
				UXArgumentIndex = 0,
				UXIdentifierScope = IdentifierScope.Names,
				IsUXNameProperty = true,
				IsUXVerbatim = true,
				IsActualDataTypeAvailable = true,
			};

			var handler = new FakeProperty
			{
				Name = "Handler",
				DeclaringType = panel,
				DataType = delegateType,
				ListItemType = delegateType,
				PropertyType = PropertyType.Delegate,
			};

			var placed = new FakeRegularEvent
			{
				Name = "Placed",
				DelegateName = "Fuse.PlacedHandler",
				DelegateReturnType = "void",
				DelegateParameterTypes = new[] { "object", "Fuse.PlacedArgs" },
			};
			var clicked = new FakeAttachedEvent
			{
				Name = "Clicked",
				DelegateName = "Fuse.Gestures.ClickedHandler",
				DelegateReturnType = "void",
				DelegateParameterTypes = null,
				DeclaringType = visual,
				AddMethodName = "AddHandler",
				RemoveMethodName = "RemoveHandler",
			};

			visual.PropertiesList.Add(attachedRow);
			visual.PropertiesList.Add(children);
			visual.EventsList.Add(clicked);

			var theme = new FakeDataType("Fuse.Theme", pinnedCompilerPayload)
			{
				IsGlobalModule = true,
				UXFunctionName = "fnName",
				UXUnaryOperatorName = "!",
			};
			theme.GlobalResourcesList.Add(new FakeGlobalResource("Fuse.Theme.Default", panel, "DefaultPanel"));

			panel.PropertiesList.Add(ctorArg);
			panel.PropertiesList.Add(children);
			panel.PropertiesList.Add(attachedRow);
			panel.PropertiesList.Add(handler);
			panel.EventsList.Add(placed);
			panel.EventsList.Add(clicked);

			return new FakeProvider(
				new IDataType[] { iBase, iNode, str, float4Type, templateType, fileSourceType, visualList, delegateType, align, visual, panel, theme, binding, generic },
				new[] { attachedRow },
				pinnedCompilerPayload);
		}

		sealed class FakeProvider : IDataTypeProvider
		{
			readonly IDataType[] _types;
			readonly FakeAttachedProperty[] _attached;
			// Simulates the compiler graph retained by CompilerDataTypeProvider.
			readonly byte[] _pinnedPayload;

			public FakeProvider(IDataType[] types, FakeAttachedProperty[] attached, byte[] pinnedPayload)
			{
				_types = types;
				_attached = attached;
				_pinnedPayload = pinnedPayload;
			}

			public IEnumerable<IDataType> DataTypes => _types;

			public IDataType TryGetTypeByName(string name) =>
				_types.FirstOrDefault(t => t.FullName == name);

			public IDataType GetTypeByGenericAlias(string alias) =>
				_types.FirstOrDefault(t => t.AutoGenericInfo?.Alias == alias);

			public IDataType GetTypeByValueBindingAlias(string alias)
			{
				alias ??= "Data";
				return _types.FirstOrDefault(t => t.ValueBindingInfo?.Alias == alias);
			}

			public IDataType GetAttachedPropertyTypeByName(string name)
			{
				if (name.Contains('.'))
					return _attached.FirstOrDefault(a => a.Name == name)?.DataType;
				return _attached.FirstOrDefault(a => a.Name.Contains('.') ? a.Name.Split('.')[1] == name : a.Name == name)?.DataType;
			}
		}

		class FakeDataType : IDataType
		{
			readonly HashSet<IDataType> _implements;
			readonly byte[] _pinnedPayload;

			public FakeDataType(string fullName, byte[] pinnedPayload, IEnumerable<IDataType> implements = null, string qualifiedName = null)
			{
				FullName = fullName;
				QualifiedName = qualifiedName ?? fullName;
				_pinnedPayload = pinnedPayload;
				_implements = new HashSet<IDataType>(implements ?? Array.Empty<IDataType>()) { this };
			}

			public List<IProperty> PropertiesList { get; } = new List<IProperty>();
			public List<IEvent> EventsList { get; } = new List<IEvent>();
			public List<IGlobalResource> GlobalResourcesList { get; } = new List<IGlobalResource>();

			public bool IsFreestanding { get; set; }
			public bool IsGenericParametrization { get; set; }
			public bool ThrowOnGenericParameterCount { get; set; }
			int _genericParameterCount;
			public int GenericParameterCount
			{
				get => ThrowOnGenericParameterCount ? throw new InvalidOperationException() : _genericParameterCount;
				set => _genericParameterCount = value;
			}
			public bool IsInnerClass { get; set; }
			public IDataType ActualIDataTypeImpl => this;
			public AutoGenericInfo AutoGenericInfo { get; set; }
			public ValueBindingInfo ValueBindingInfo { get; set; }
			public bool HasUXConstructor { get; set; }
			public bool IsValueType { get; set; }
			public bool IsString { get; set; }
			public string QualifiedName { get; }
			public string FullName { get; }
			public string ImplicitPropertySetter { get; set; }
			public string UXFunctionName { get; set; }
			public string UXUnaryOperatorName { get; set; }
			public IEnumerable<string> UXTestBootstrapperFor { get; set; } = Array.Empty<string>();
			public IDataType UXTestBootstrapper { get; set; }
			public IEnumerable<string> Metadata { get; set; }
			public IEnumerable<IProperty> Properties => PropertiesList;
			public IEnumerable<IEvent> Events => EventsList;
			public IEnumerable<IGlobalResource> GlobalResources => GlobalResourcesList;
			public ContentMode ContentMode { get; set; } = ContentMode.Default;
			public bool IsGlobalModule { get; set; }

			public bool Implements(IDataType interfaceType) =>
				interfaceType != null && _implements.Contains(interfaceType);

			public string GetMissingPropertyHint(string propName) => null;
		}

		sealed class FakeEnum : FakeDataType, IEnum
		{
			public FakeEnum(string fullName, byte[] pinnedPayload, IEnumerable<Literal> literals)
				: base(fullName, pinnedPayload)
			{
				Literals = literals;
			}

			public IEnumerable<Literal> Literals { get; }
		}

		class FakeProperty : IProperty
		{
			public bool IsUXNameProperty { get; set; }
			public bool IsUXFileNameProperty { get; set; }
			public bool IsUXAutoNameTableProperty { get; set; }
			public bool IsUXAutoClassNameProperty { get; set; }
			public bool IsActualDataTypeAvailable { get; set; } = true;
			public bool IsOfGenericArgumentType { get; set; }
			public bool IsUXVerbatim { get; set; }
			public string UXAuxNameTable { get; set; }
			public IdentifierScope UXIdentifierScope { get; set; } = IdentifierScope.Globals;
			public int UXArgumentIndex { get; set; } = -1;
			public bool ThrowOnListItemType { get; set; }
			IDataType _listItemType;
			public IDataType ListItemType
			{
				get => ThrowOnListItemType ? throw new InvalidOperationException() : _listItemType;
				set => _listItemType = value;
			}
			public IDataType DeclaringType { get; set; }
			public string Name { get; set; }
			public IDataType DataType { get; set; }
			public PropertyType PropertyType { get; set; }
			public AutoBindingType AutoBindingType { get; set; } = AutoBindingType.None;
			public bool IsConstructorArgument { get; set; }

			public bool Accepts(IDataType type)
			{
				if (PropertyType == PropertyType.List)
					return type.ActualIDataTypeImpl.Implements(ListItemType);
				if (PropertyType == PropertyType.Reference || PropertyType == PropertyType.Atomic)
					return type.ActualIDataTypeImpl.Implements(DataType);
				throw new Exception();
			}
		}

		class FakeMutableProperty : FakeProperty, IMutableProperty
		{
			public string OriginSetterName { get; set; }
			public bool CanGet { get; set; }
			public bool CanSet { get; set; }
		}

		sealed class FakeAttachedProperty : FakeMutableProperty, IAttachedProperty
		{
			public bool ThrowOnGetMethodName { get; set; }
			public string SetMethodName { get; set; }
			public string GetMethodName => ThrowOnGetMethodName ? throw new NullReferenceException() : null;
			public IDataType OwnerType { get; set; }
		}

		sealed class FakeConstructorArgument : FakeProperty, IConstructorArgument
		{
			public string DefaultValue { get; set; }
		}

		class FakeRegularEvent : IRegularEvent
		{
			public string Name { get; set; }
			public string DelegateName { get; set; }
			public string DelegateReturnType { get; set; }
			public string[] DelegateParameterTypes { get; set; }
		}

		sealed class FakeAttachedEvent : FakeRegularEvent, IAttachedEvent
		{
			public IDataType DeclaringType { get; set; }
			public string AddMethodName { get; set; }
			public string RemoveMethodName { get; set; }
		}

		sealed class FakeGlobalResource : IGlobalResource
		{
			public FakeGlobalResource(string fullPath, IDataType dataType, string globalSymbol)
			{
				FullPath = fullPath;
				DataType = dataType;
				GlobalSymbol = globalSymbol;
			}

			public string FullPath { get; }
			public IDataType DataType { get; }
			public string GlobalSymbol { get; }
		}
	}
}
