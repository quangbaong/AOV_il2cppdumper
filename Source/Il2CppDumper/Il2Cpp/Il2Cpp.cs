using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace Il2CppDumper
{
    public abstract class Il2Cpp : BinaryStream
    {
        private Il2CppMetadataRegistration pMetadataRegistration;
        private Il2CppCodeRegistration pCodeRegistration;
        private List<KeyValuePair<string, long>> imageMethodHints;
        public int SkippedRgctxModuleCount { get; private set; }
        public ulong[] methodPointers;
        public ulong[] genericMethodPointers;
        public ulong[] invokerPointers;
        public ulong[] customAttributeGenerators;
        public ulong[] reversePInvokeWrappers;
        public ulong[] unresolvedVirtualCallPointers;
        private ulong[] fieldOffsets;
        public Il2CppType[] types;
        private readonly Dictionary<ulong, Il2CppType> typeDic = new();
        public ulong[] metadataUsages;
        private Il2CppGenericMethodFunctionsDefinitions[] genericMethodTable;
        public ulong[] genericInstPointers;
        public Il2CppGenericInst[] genericInsts;
        public Il2CppMethodSpec[] methodSpecs;
        public Dictionary<int, List<Il2CppMethodSpec>> methodDefinitionMethodSpecs = new();
        public Dictionary<Il2CppMethodSpec, ulong> methodSpecGenericMethodPointers = new();
        private bool fieldOffsetsArePointers;
        protected long metadataUsagesCount;
        public Dictionary<string, Il2CppCodeGenModule> codeGenModules;
        public Dictionary<string, ulong[]> codeGenModuleMethodPointers;
        public Dictionary<string, Dictionary<uint, Il2CppRGCTXDefinition[]>> rgctxsDictionary;
        public bool IsDumped;

        public abstract ulong MapVATR(ulong addr);
        public abstract ulong MapRTVA(ulong addr);
        public abstract bool Search();
        public abstract bool PlusSearch(int methodCount, int typeDefinitionsCount, int imageCount);
        public abstract bool SymbolSearch();
        public abstract SectionHelper GetSectionHelper(int methodCount, int typeDefinitionsCount, int imageCount);
        public abstract bool CheckDump();

        protected Il2Cpp(Stream stream) : base(stream) { }

        public void SetProperties(double version, long metadataUsagesCount)
        {
            Version = version;
            this.metadataUsagesCount = metadataUsagesCount;
        }

        /// <summary>
        /// Supplies metadata-derived image names and method counts. Some AOV builds
        /// keep the native code-gen module name strings encrypted in .rodata; the
        /// dumper can still map those modules by their method counts.
        /// </summary>
        public void SetImageHints(Metadata metadata)
        {
            imageMethodHints = new List<KeyValuePair<string, long>>();
            foreach (var image in metadata.imageDefs)
            {
                long methodCount = 0;
                for (int i = 0; i < image.typeCount; i++)
                {
                    int typeIndex = image.typeStart + i;
                    if (typeIndex >= 0 && typeIndex < metadata.typeDefs.Length)
                    {
                        methodCount += metadata.typeDefs[typeIndex].method_count;
                    }
                }
                imageMethodHints.Add(new KeyValuePair<string, long>(
                    metadata.GetStringFromIndex(image.nameIndex), methodCount));
            }
        }

        protected bool AutoPlusInit(ulong codeRegistration, ulong metadataRegistration)
        {
            if (codeRegistration != 0)
            {
			    var limit = this is WebAssemblyMemory ? 0x35000u : 0x50000u; //TODO
                if (Version >= 24.2)
                {
                    pCodeRegistration = MapVATR<Il2CppCodeRegistration>(codeRegistration);
					if (Version == 31)
                    {
                        if (pCodeRegistration.genericMethodPointersCount > limit)
                        {
                            codeRegistration -= PointerSize * 2;
                        }
                        else
                        {
                            Version = 29;
                            Console.WriteLine($"Change il2cpp version to: {Version}");
                        }
                    }
                    if (Version == 29)
                    {
                        if (pCodeRegistration.genericMethodPointersCount > limit) //TODO
                        {
                            Version = 29.1;
                            codeRegistration -= PointerSize * 2;
                            Console.WriteLine($"Change il2cpp version to: {Version}");
                        }
                    }
                    if (Version == 27)
                    {
                        if (pCodeRegistration.reversePInvokeWrapperCount > limit) //TODO
                        {
                            Version = 27.1;
                            codeRegistration -= PointerSize;
                            MainForm.Log($"Change il2cpp version to: {Version}");
                        }
                    }
                    if (Version == 24.4)
                    {
                        codeRegistration -= PointerSize * 2;
                        if (pCodeRegistration.reversePInvokeWrapperCount > limit) //TODO
                        {
                            Version = 24.5;
                            codeRegistration -= PointerSize;
                            MainForm.Log($"Change il2cpp version to: {Version}");
                        }
                    }
                    if (Version == 24.2)
                    {
                        if (pCodeRegistration.interopDataCount == 0) //TODO
                        {
                            Version = 24.3;
                            codeRegistration -= PointerSize * 2;
                            MainForm.Log($"Change il2cpp version to: {Version}");
                        }
                    }
                }
            }
            MainForm.Log("CodeRegistration : {0:x}", codeRegistration);
            MainForm.Log("MetadataRegistration : {0:x}", metadataRegistration);
            if (codeRegistration != 0 && metadataRegistration != 0)
            {
                Init(codeRegistration, metadataRegistration);
                return true;
            }
            return false;
        }

        public virtual void Init(ulong codeRegistration, ulong metadataRegistration)
        {
            pCodeRegistration = MapVATR<Il2CppCodeRegistration>(codeRegistration);
            var limit = this is WebAssemblyMemory ? 0x35000u : 0x50000u; //TODO
            if (Version == 27 && pCodeRegistration.invokerPointersCount > limit) //TODO
            {
                Version = 27.1;
                MainForm.Log($"Change il2cpp version to: {Version}");
                pCodeRegistration = MapVATR<Il2CppCodeRegistration>(codeRegistration);
            }
            if (Version == 27.1)
            {
                var pCodeGenModules = MapVATR<ulong>(pCodeRegistration.codeGenModules, pCodeRegistration.codeGenModulesCount);
                foreach (var pCodeGenModule in pCodeGenModules)
                {
                    var codeGenModule = MapVATR<Il2CppCodeGenModule>(pCodeGenModule);
                    if (codeGenModule.rgctxsCount > 0)
                    {
                        var rgctxs = MapVATR<Il2CppRGCTXDefinition>(codeGenModule.rgctxs, codeGenModule.rgctxsCount);
                        if (rgctxs.All(x => x.data.rgctxDataDummy > limit))
                        {
                            Version = 27.2;
                            Console.WriteLine($"Change il2cpp version to: {Version}");
                        }
                        break;
                    }
                }
            }
            if (Version == 24.4 && pCodeRegistration.invokerPointersCount > limit) //TODO
            {
                Version = 24.5;
                MainForm.Log($"Change il2cpp version to: {Version}");
                pCodeRegistration = MapVATR<Il2CppCodeRegistration>(codeRegistration);
            }
            if (Version == 24.2 && pCodeRegistration.codeGenModules == 0) //TODO
            {
                Version = 24.3;
                MainForm.Log($"Change il2cpp version to: {Version}");
                pCodeRegistration = MapVATR<Il2CppCodeRegistration>(codeRegistration);
            }
            pMetadataRegistration = MapVATR<Il2CppMetadataRegistration>(metadataRegistration);
            genericMethodPointers = MapVATR<ulong>(pCodeRegistration.genericMethodPointers, pCodeRegistration.genericMethodPointersCount);
            invokerPointers = MapVATR<ulong>(pCodeRegistration.invokerPointers, pCodeRegistration.invokerPointersCount);
            if (Version < 27)
            {
                customAttributeGenerators = MapVATR<ulong>(pCodeRegistration.customAttributeGenerators, pCodeRegistration.customAttributeCount);
            }
            if (Version > 16 && Version < 27)
            {
                metadataUsages = MapVATR<ulong>(pMetadataRegistration.metadataUsages, metadataUsagesCount);
            }
            if (Version >= 22)
            {
                if (pCodeRegistration.reversePInvokeWrapperCount != 0)
                    reversePInvokeWrappers = MapVATR<ulong>(pCodeRegistration.reversePInvokeWrappers, pCodeRegistration.reversePInvokeWrapperCount);
                if (pCodeRegistration.unresolvedVirtualCallCount != 0)
                    unresolvedVirtualCallPointers = MapVATR<ulong>(pCodeRegistration.unresolvedVirtualCallPointers, pCodeRegistration.unresolvedVirtualCallCount);
            }
            genericInstPointers = MapVATR<ulong>(pMetadataRegistration.genericInsts, pMetadataRegistration.genericInstsCount);
            genericInsts = Array.ConvertAll(genericInstPointers, MapVATR<Il2CppGenericInst>);
            fieldOffsetsArePointers = Version > 21;
            if (Version == 21)
            {
                var fieldTest = MapVATR<uint>(pMetadataRegistration.fieldOffsets, 6);
                fieldOffsetsArePointers = fieldTest[0] == 0 && fieldTest[1] == 0 && fieldTest[2] == 0 && fieldTest[3] == 0 && fieldTest[4] == 0 && fieldTest[5] > 0;
            }
            if (fieldOffsetsArePointers)
            {
                fieldOffsets = MapVATR<ulong>(pMetadataRegistration.fieldOffsets, pMetadataRegistration.fieldOffsetsCount);
            }
            else
            {
                fieldOffsets = Array.ConvertAll(MapVATR<uint>(pMetadataRegistration.fieldOffsets, pMetadataRegistration.fieldOffsetsCount), x => (ulong)x);
            }
            var pTypes = MapVATR<ulong>(pMetadataRegistration.types, pMetadataRegistration.typesCount);
            types = new Il2CppType[pMetadataRegistration.typesCount];
            for (var i = 0; i < pMetadataRegistration.typesCount; ++i)
            {
                types[i] = MapVATR<Il2CppType>(pTypes[i]);
                 types[i].Init(Version);
                typeDic.Add(pTypes[i], types[i]);
            }
            if (Version >= 24.2)
            {
                var pCodeGenModules = MapVATR<ulong>(pCodeRegistration.codeGenModules, pCodeRegistration.codeGenModulesCount);
                var moduleDefinitions = new List<Il2CppCodeGenModule>(pCodeGenModules.Length);
                var rawModuleNames = new List<string>(pCodeGenModules.Length);
                foreach (var pCodeGenModule in pCodeGenModules)
                {
                    var definition = MapVATR<Il2CppCodeGenModule>(pCodeGenModule);
                    moduleDefinitions.Add(definition);
                    rawModuleNames.Add(ReadStringToNull(MapVATR(definition.moduleName)));
                }
                var resolvedModuleNames = ResolveCodeGenModuleNames(rawModuleNames, moduleDefinitions);
                codeGenModules = new Dictionary<string, Il2CppCodeGenModule>(pCodeGenModules.Length, StringComparer.Ordinal);
                codeGenModuleMethodPointers = new Dictionary<string, ulong[]>(pCodeGenModules.Length, StringComparer.Ordinal);
                rgctxsDictionary = new Dictionary<string, Dictionary<uint, Il2CppRGCTXDefinition[]>>(pCodeGenModules.Length, StringComparer.Ordinal);
                for (int moduleIndex = 0; moduleIndex < pCodeGenModules.Length; moduleIndex++)
                {
                    var codeGenModule = moduleDefinitions[moduleIndex];
                    var moduleName = resolvedModuleNames[moduleIndex];
                    codeGenModules.Add(moduleName, codeGenModule);
                    ulong[] methodPointers;
                    try
                    {
                        methodPointers = MapVATR<ulong>(codeGenModule.methodPointers, codeGenModule.methodPointerCount);
                    }
                    catch
                    {
                        methodPointers = new ulong[codeGenModule.methodPointerCount];
                    }
                    codeGenModuleMethodPointers.Add(moduleName, methodPointers);

                    var rgctxsDefDictionary = new Dictionary<uint, Il2CppRGCTXDefinition[]>();
                    rgctxsDictionary.Add(moduleName, rgctxsDefDictionary);
                    if (codeGenModule.rgctxsCount > 0)
                    {
                        try
                        {
                            var rgctxs = MapVATR<Il2CppRGCTXDefinition>(codeGenModule.rgctxs, codeGenModule.rgctxsCount);
                            var rgctxRanges = MapVATR<Il2CppTokenRangePair>(codeGenModule.rgctxRanges, codeGenModule.rgctxRangesCount);
                            foreach (var rgctxRange in rgctxRanges)
                            {
                                int start = rgctxRange.range.start;
                                int length = rgctxRange.range.length;
                                if (start < 0 || length < 0 || start > rgctxs.Length - length)
                                {
                                    throw new InvalidDataException("invalid RGCTX range");
                                }
                                var rgctxDefs = new Il2CppRGCTXDefinition[length];
                                Array.Copy(rgctxs, start, rgctxDefs, 0, length);
                                rgctxsDefDictionary[rgctxRange.token] = rgctxDefs;
                            }
                        }
                        catch
                        {
                            // Protected/relocated IL2CPP images can contain placeholder
                            // RGCTX pointers. Metadata-only dumping can continue without
                            // these optional generic-context definitions.
                            rgctxsDefDictionary.Clear();
                            SkippedRgctxModuleCount++;
                        }
                    }
                }
                if (SkippedRgctxModuleCount > 0)
                {
                    MainForm.Log($"WARNING: skipped RGCTX data for {SkippedRgctxModuleCount} codegen module(s) because the tables are unreadable in this protected image.", Brushes.Yellow);
                }
            }
            else
            {
                methodPointers = MapVATR<ulong>(pCodeRegistration.methodPointers, pCodeRegistration.methodPointersCount);
            }
            genericMethodTable = MapVATR<Il2CppGenericMethodFunctionsDefinitions>(pMetadataRegistration.genericMethodTable, pMetadataRegistration.genericMethodTableCount);
            methodSpecs = MapVATR<Il2CppMethodSpec>(pMetadataRegistration.methodSpecs, pMetadataRegistration.methodSpecsCount);
            foreach (var table in genericMethodTable)
            {
                if (table.genericMethodIndex < 0 || table.genericMethodIndex >= methodSpecs.Length)
                {
                    continue;
                }
                if (table.indices.methodIndex < 0 || table.indices.methodIndex >= genericMethodPointers.Length)
                {
                    continue;
                }
                var methodSpec = methodSpecs[table.genericMethodIndex];
                var methodDefinitionIndex = methodSpec.methodDefinitionIndex;
                if (!methodDefinitionMethodSpecs.TryGetValue(methodDefinitionIndex, out var list))
                {
                    list = new List<Il2CppMethodSpec>();
                    methodDefinitionMethodSpecs.Add(methodDefinitionIndex, list);
                }
                list.Add(methodSpec);
                methodSpecGenericMethodPointers[methodSpec] = genericMethodPointers[table.indices.methodIndex];
            }
        }

        private string[] ResolveCodeGenModuleNames(List<string> rawNames,
            List<Il2CppCodeGenModule> modules)
        {
            string[] names = rawNames.ToArray();
            if (imageMethodHints == null || imageMethodHints.Count == 0)
            {
                return names;
            }

            var knownNames = new HashSet<string>(imageMethodHints.Select(x => x.Key), StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var assigned = new bool[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (rawNames[i] != null && knownNames.Contains(rawNames[i]) && used.Add(rawNames[i]))
                {
                    assigned[i] = true;
                }
            }

            var unusedByCount = new Dictionary<long, SortedSet<string>>();
            foreach (var hint in imageMethodHints)
            {
                if (used.Contains(hint.Key))
                {
                    continue;
                }
                if (!unusedByCount.TryGetValue(hint.Value, out var set))
                {
                    set = new SortedSet<string>(StringComparer.Ordinal);
                    unusedByCount.Add(hint.Value, set);
                }
                set.Add(hint.Key);
            }

            // Resolve encrypted module names by their method counts first.
            for (int i = 0; i < names.Length; i++)
            {
                if (assigned[i])
                {
                    continue;
                }
                if (unusedByCount.TryGetValue(modules[i].methodPointerCount, out var set) && set.Count == 1)
                {
                    names[i] = set.Min;
                    set.Remove(names[i]);
                    used.Add(names[i]);
                    assigned[i] = true;
                }
            }

            // Equal method counts are ambiguous. Use stable ordinal order for the
            // remaining modules (typically zero-method Unity engine stubs).
            var remainingNames = imageMethodHints
                .Select(x => x.Key)
                .Where(x => !used.Contains(x))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            int nextName = 0;
            for (int i = 0; i < names.Length; i++)
            {
                if (assigned[i])
                {
                    continue;
                }
                if (nextName < remainingNames.Count)
                {
                    names[i] = remainingNames[nextName++];
                    assigned[i] = true;
                }
                else
                {
                    names[i] = rawNames[i] ?? $"module_{i}";
                }
            }
            return names;
        }

        public T MapVATR<T>(ulong addr) where T : new()
        {
            return ReadClass<T>(MapVATR(addr));
        }

        public T[] MapVATR<T>(ulong addr, ulong count) where T : new()
        {
            return ReadClassArray<T>(MapVATR(addr), count);
        }
		
        public T[] MapVATR<T>(ulong addr, long count) where T : new()
        {
            return ReadClassArray<T>(MapVATR(addr), count);
        }

        public int GetFieldOffsetFromIndex(int typeIndex, int fieldIndexInType, int fieldIndex, bool isValueType, bool isStatic)
        {
            try
            {
                var offset = -1;
                if (fieldOffsetsArePointers)
                {
                    var ptr = fieldOffsets[typeIndex];
                    if (ptr > 0)
                    {
                        Position = MapVATR(ptr) + 4ul * (ulong)fieldIndexInType;
                        offset = ReadInt32();
                    }
                }
                else
                {
                    offset = (int)fieldOffsets[fieldIndex];
                }
                if (offset > 0)
                {
                    if (isValueType && !isStatic)
                    {
                        if (Is32Bit)
                        {
                            offset -= 8;
                        }
                        else
                        {
                            offset -= 16;
                        }
                    }
                }
                return offset;
            }
            catch
            {
                return -1;
            }
        }

        public Il2CppType GetIl2CppType(ulong pointer)
        {
            if (!typeDic.TryGetValue(pointer, out var type))
            {
                return null;
            }
            return type;
        }


        public ulong GetMethodPointer(string imageName, Il2CppMethodDefinition methodDef)
        {
            if (Version >= 24.2)
            {
                var methodToken = methodDef.token;
                var ptrs = codeGenModuleMethodPointers[imageName];
                var methodPointerIndex = methodToken & 0x00FFFFFFu;
                return ptrs[methodPointerIndex - 1];
            }
            else
            {
                var methodIndex = methodDef.methodIndex;
                if (methodIndex >= 0)
                {
                    return methodPointers[methodIndex];
                }
            }
            return 0;
        }

        public virtual ulong GetRVA(ulong pointer)
        {
            return pointer;
        }
    }
}
