using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace XinjeXdp.Worker
{
    /// <summary>
    /// Dynamically resolves .NET Reactor obfuscated types, fields, and methods in XDPPro.exe
    /// using unobfuscated public anchors, type signatures, and IL field/method references.
    /// Zero hardcoded obfuscated names and zero version whitelists.
    /// </summary>
    public sealed class XdpSymbolMap
    {
        private static readonly BindingFlags All =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static readonly BindingFlags AllDeclared = All | BindingFlags.DeclaredOnly;

        // Core types
        public Type ConfigInitType { get; private set; }
        public MethodInfo ConfigInitMethod { get; private set; }
        public Type EntryRegistrationType { get; private set; }
        public Type ProjectType { get; private set; }
        public Type PlcType { get; private set; }
        public Type SaveOuterType { get; private set; }
        public Type SaveClosureType { get; private set; }
        public Type SysLibHelperType { get; private set; }

        // Optional startup init types/methods
        public MethodInfo RegTableInitMethod { get; private set; }       // Init1: GetRegCount / ErrCodeEnum()
        public MethodInfo LangInitMethod { get; private set; }           // Init2: XMLLangage / void()
        public MethodInfo HwCfgInitMethod { get; private set; }          // Init3: HardwareCfgIniReader / void()
        public MethodInfo CompileOptInitMethod { get; private set; }     // Init4: IsRemoveComment / bool()
        public List<(Type Type, FieldInfo Field)> HeadlessSingletons { get; } = new List<(Type, FieldInfo)>();
        public FieldInfo TypeRegistryListField { get; private set; }     // static List<Type>

        // Project static fields
        public FieldInfo PrjPlcListField { get; private set; }           // static List<PlcType>
        public FieldInfo PrjCurrentPlcField { get; private set; }        // static PlcType
        public FieldInfo PrjIpDeviceListField { get; private set; }      // static List<IPDeviceBase>
        public List<FieldInfo> PrjMesSaveFields { get; } = new List<FieldInfo>(); // static ProjectMesSave
        public FieldInfo PrjTmpDirField { get; private set; }            // static string (tmp\<pid>\)
        public FieldInfo PrjCurrentPathField { get; private set; }       // static string (current .xdp path)

        // SaveClosure members
        public FieldInfo[] SaveClosurePathFields { get; private set; }   // 2 string fields
        public MethodInfo SaveClosureInvokeMethod { get; private set; }  // void()

        // PLC members
        public MethodInfo PlcCreateMethod { get; private set; }          // static PlcType(string)
        public FieldInfo PlcLadMgrField { get; private set; }
        public FieldInfo PlcCommentMgrField { get; private set; }
        public FieldInfo PlcActiveLadModField { get; private set; }
        public FieldInfo PlcInfoField { get; private set; }              // PLCInfoStruct
        public FieldInfo PlcDataField { get; private set; }              // PLCData

        // ModelModule concrete members
        public Type ModelImplType { get; private set; }
        public MethodInfo ModelGetCatalogMethod { get; private set; }    // List<PLCSelStruct>()
        public MethodInfo ModelSwitchMethod { get; private set; }        // bool(ModelInfoID)

        // IECCore concrete members
        public Type IecImplType { get; private set; }
        public FieldInfo IecUtmField { get; private set; }               // UserTypeManager
        public FieldInfo IecPmField { get; private set; }                // POUManager
        public FieldInfo IecGvtmField { get; private set; }              // GlobalVarTableManager
        public FieldInfo IecDavField { get; private set; }               // LibContainer (Dav)
        public FieldInfo DavLibsField { get; private set; }              // List<IecLib>
        public FieldInfo DavSysLibMgrField { get; private set; }         // SysLibMgr
        public FieldInfo LibTypeTablesField { get; private set; }        // List<UserStructTypeTable>
        public FieldInfo LibPousField { get; private set; }              // List<IPOU>
        public FieldInfo LibRootFolderField { get; private set; }        // RootFolder
        public FieldInfo FolderPousField { get; private set; }           // List<IPOU>
        public MethodInfo SysLibMgrInitMethod { get; private set; }      // void()
        public MethodInfo SysLibMgrFindMethod { get; private set; }      // IecLib(string)
        public MethodInfo SyncSymbolTablesMethod { get; private set; }   // static void(PlcType)
        public FieldInfo StructTableModifyEventField { get; private set; } // IECDataModifyEvent

        // Ladder members
        public Type LadMgrType { get; private set; }
        public FieldInfo LadMgrModListField { get; private set; }        // List<LadMod>
        public MethodInfo LadMgrCheckAllMethod { get; private set; }     // ErrCodeEnum()
        public MethodInfo LadMgrCheckPlcMethod { get; private set; }     // ErrCodeEnum(PlcType)

        public Type LadModType { get; private set; }
        public FieldInfo LadModCaptionField { get; private set; }        // string
        public FieldInfo LadModGridField { get; private set; }           // LadGrid
        public FieldInfo LadModIlField { get; private set; }             // IlObj
        public FieldInfo LadModGraphicFlagField { get; private set; }    // bool

        public Type LadGridType { get; private set; }
        public FieldInfo LadGridActiveRowsField { get; private set; }    // int (backing field of SetRows)
        public MethodInfo LadGridSerializeMethod { get; private set; }   // string()
        public MethodInfo LadGridGetNodeMethod { get; private set; }     // LadNode(int, int)
        public MethodInfo LadGridToIlMethod { get; private set; }        // bool(IlObj, List<>, string&, Dict<string, InstExInfo>&)
        public MethodInfo LadGridSetRowsMethod { get; private set; }     // SpecialName void(int)
        public MethodInfo LadGridSetNodeMethod { get; private set; }     // void(int, int, string)

        public Type IlObjType { get; private set; }
        public MethodInfo IlObjSetTextMethod { get; private set; }       // SpecialName void(string)
        public MethodInfo IlObjCheckMethod { get; private set; }         // ErrCodeEnum()
        public MethodInfo IlObjCountMethod { get; private set; }         // int() (Count getter)
        public MethodInfo IlObjGetNodeMethod { get; private set; }       // SpecialName LadNode(int)
        public MethodInfo IlObjToLadderMethod { get; private set; }      // bool(LadGrid, List<>)

        // LadNode (cell) fields
        public FieldInfo CellClassicNodeField { get; private set; }      // Dll_ClassicNode
        public FieldInfo CellPouNodeField { get; private set; }          // Dll_POUNode

        public Dictionary<string, string> Diagnostics { get; } = new Dictionary<string, string>();

        public static XdpSymbolMap Resolve(Assembly xdpAsm)
        {
            var map = new XdpSymbolMap();
            var types = SafeGetTypes(xdpAsm);

            // 1. PlcType: unique type with public GetModelModule() and GetIECPOUCore()
            map.PlcType = RequireSingle(
                types.Where(t => !t.IsInterface && t.GetMethod("GetModelModule", All) != null && t.GetMethod("GetIECPOUCore", All) != null),
                "PlcType (GetModelModule + GetIECPOUCore)");

            // 2. EntryRegistrationType: type with >= 25 non-public static void() methods (startup registrations)
            map.EntryRegistrationType = RequireSingle(
                types.Where(t => !t.IsInterface &&
                    t.GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Count(m => !m.IsSpecialName && m.GetParameters().Length == 0 && m.ReturnType == typeof(void)) >= 25),
                "EntryRegistrationType (>=25 private static void() methods)");

            // 3. ProjectType: has static PlcType field + static List<PlcType> field
            map.ProjectType = RequireSingle(
                types.Where(t => {
                    var sfs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    return sfs.Any(f => f.FieldType == map.PlcType) &&
                           sfs.Any(f => IsGenericListOf(f.FieldType, map.PlcType));
                }),
                "ProjectType (static PlcType + List<PlcType>)");

            var prjStaticFields = map.ProjectType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            map.PrjCurrentPlcField = prjStaticFields.First(f => f.FieldType == map.PlcType);
            map.PrjPlcListField = prjStaticFields.First(f => IsGenericListOf(f.FieldType, map.PlcType));
            map.PrjIpDeviceListField = prjStaticFields.FirstOrDefault(f =>
                f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                f.FieldType.GetGenericArguments()[0].Name == "IPDeviceBase");
            foreach (var f in prjStaticFields.Where(f => f.FieldType.Name == "ProjectMesSave"))
                map.PrjMesSaveFields.Add(f);

            // 4. SaveOuterType & SaveClosureType
            map.SaveOuterType = RequireSingle(
                types.Where(t => t.GetMethod("OpenPrj", All) != null && t.GetMethod("SaveAs", All) != null),
                "SaveOuterType (OpenPrj + SaveAs)");
            map.SaveClosureType = RequireSingle(
                map.SaveOuterType.GetNestedTypes(All).Where(nt => {
                    var fs = nt.GetFields(AllDeclared);
                    var ms = nt.GetMethods(AllDeclared).Where(m => !m.IsSpecialName).ToArray();
                    return fs.Length == 2 && fs.All(f => f.FieldType == typeof(string)) &&
                           ms.Length == 1 && ms[0].ReturnType == typeof(void) && ms[0].GetParameters().Length == 0;
                }),
                "SaveClosureType (nested in SaveOuter: 2 string fields + 1 void() method)");
            map.SaveClosurePathFields = map.SaveClosureType.GetFields(AllDeclared);
            map.SaveClosureInvokeMethod = map.SaveClosureType.GetMethods(AllDeclared).First(m => !m.IsSpecialName);

            // Resolve Project static string fields (TmpDir & CurrentPath)
            var prjStrings = prjStaticFields.Where(f => f.FieldType == typeof(string)).ToArray();
            // Check IL of SaveClosureInvokeMethod and SaveOuter.OpenPrj/SaveAs to find TmpDir vs CurrentPath; fallback to field layout
            var saveRefs = FindStaticFieldRefsInIl(map.SaveClosureInvokeMethod, map.ProjectType, typeof(string));
            var openMethod = map.SaveOuterType.GetMethod("OpenPrj", All);
            var openRefs = openMethod != null ? FindStaticFieldRefsInIl(openMethod, map.ProjectType, typeof(string)) : new List<FieldInfo>();

            // TmpDir is referenced inside SaveClosure (saves into tmpDir) or is the 3rd empty string field before the regex '[<>:"\\|?*]'
            var nonRegexPrjStrings = prjStrings.Where(f => {
                string v = f.GetValue(null) as string;
                return string.IsNullOrEmpty(v) || !v.Contains("<");
            }).ToArray();

            if (nonRegexPrjStrings.Length >= 3)
            {
                map.PrjCurrentPathField = nonRegexPrjStrings[0];
                map.PrjTmpDirField = nonRegexPrjStrings[2];
            }
            else if (nonRegexPrjStrings.Length >= 2)
            {
                map.PrjCurrentPathField = nonRegexPrjStrings[0];
                map.PrjTmpDirField = nonRegexPrjStrings[1];
            }
            // Refine using IL if SaveClosure directly references a single static string field on ProjectType
            if (saveRefs.Count == 1 && nonRegexPrjStrings.Contains(saveRefs[0]))
            {
                map.PrjTmpDirField = saveRefs[0];
            }

            // 5. Optional startup initializers
            // ConfigInit: >= 40 nested types + static bool()
            map.ConfigInitType = types.FirstOrDefault(t =>
                !t.IsInterface && t.GetNestedTypes(AllDeclared).Length >= 40 &&
                t.GetMethods(AllDeclared).Any(m => m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0));
            if (map.ConfigInitType != null)
            {
                map.ConfigInitMethod = map.ConfigInitType.GetMethods(AllDeclared)
                    .FirstOrDefault(m => m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0);
            }

            // Init1: has GetRegCount & GetFastRegSectionTable + static ErrCodeEnum()
            var init1 = types.FirstOrDefault(t => t.GetMethod("GetRegCount", All) != null && t.GetMethod("GetFastRegSectionTable", All) != null);
            map.RegTableInitMethod = init1?.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.IsStatic && !m.IsSpecialName && m.ReturnType.Name == "ErrCodeEnum" && m.GetParameters().Length == 0);

            // Init2: has static XMLLangage field + static void()
            var init2 = types.FirstOrDefault(t => t.GetFields(AllDeclared).Any(f => f.IsStatic && f.FieldType.Name == "XMLLangage"));
            map.LangInitMethod = init2?.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(void) && m.GetParameters().Length == 0);

            // Init3: has static HardwareCfgIniReader field + static void()
            var init3 = types.FirstOrDefault(t => t.GetFields(AllDeclared).Any(f => f.IsStatic && f.FieldType.Name == "HardwareCfgIniReader"));
            map.HwCfgInitMethod = init3?.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(void) && m.GetParameters().Length == 0);

            // Init4: has IsRemoveComment & IsEncryptCFunc properties + static bool()
            var init4 = types.FirstOrDefault(t => t.GetProperty("IsRemoveComment", All) != null && t.GetProperty("IsEncryptCFunc", All) != null);
            map.CompileOptInitMethod = init4?.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0);

            // Headless DockContent singletons (TreeView & AddMsg)
            foreach (var anchor in new[] { ("TreeView", true), ("AddMsg", false) })
            {
                var dt = types.FirstOrDefault(t =>
                    t.BaseType != null && t.BaseType.Name == "DockContent" &&
                    (anchor.Item2 ? t.GetProperty(anchor.Item1, All) != null : t.GetMethod(anchor.Item1, All) != null));
                var sf = dt?.GetFields(AllDeclared).FirstOrDefault(f => f.IsStatic && f.FieldType == dt);
                if (dt != null && sf != null) map.HeadlessSingletons.Add((dt, sf));
            }

            // TypeRegistryListField: static List<Type> in a small helper class (F <= 10)
            foreach (var t in types)
            {
                var fs = t.GetFields(AllDeclared);
                if (fs.Length > 10) continue;
                var lt = fs.FirstOrDefault(f => f.IsStatic && IsGenericListOf(f.FieldType, typeof(Type)));
                if (lt != null) { map.TypeRegistryListField = lt; break; }
            }

            // 6. PLC members
            map.PlcCreateMethod = RequireSingle(
                map.PlcType.GetMethods(AllDeclared).Where(m =>
                    m.IsStatic && m.ReturnType == map.PlcType &&
                    m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)),
                "PlcType.Create(string)");

            var plcFields = map.PlcType.GetFields(AllDeclared);
            map.PlcInfoField = plcFields.FirstOrDefault(f => !f.IsStatic && f.FieldType.Name == "PLCInfoStruct");
            map.PlcDataField = plcFields.FirstOrDefault(f => !f.IsStatic && f.FieldType.Name == "PLCData");
            map.PlcCommentMgrField = plcFields.FirstOrDefault(f => !f.IsStatic && f.FieldType.GetMethod("GetRegComments", All) != null);

            // 7. ModelImpl & IecImpl concrete types
            var iModelType = map.PlcType.GetMethod("GetModelModule", All).ReturnType;
            map.ModelImplType = RequireSingle(
                types.Where(t => !t.IsInterface && iModelType.IsAssignableFrom(t)),
                "ModelImplType (implements IModelCore)");
            map.ModelGetCatalogMethod = RequireSingle(
                map.ModelImplType.GetMethods(AllDeclared).Where(m =>
                    !m.IsStatic && !m.IsSpecialName && m.GetParameters().Length == 0 &&
                    m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(List<>) &&
                    m.ReturnType.GetGenericArguments()[0].Name == "PLCSelStruct"),
                "ModelImpl.GetCatalog()");
            var modelSwitchCandidates = map.ModelImplType.GetMethods(AllDeclared).Where(m =>
                !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "ModelInfoID").ToList();
            map.ModelSwitchMethod = modelSwitchCandidates.Count == 1
                ? modelSwitchCandidates[0]
                : RequireSingle(
                    modelSwitchCandidates.Where(m => !m.IsPublic),
                    "ModelImpl.SwitchModel(ModelInfoID) [non-public]");

            var iIecType = map.PlcType.GetMethod("GetIECPOUCore", All).ReturnType;
            map.IecImplType = RequireSingle(
                types.Where(t => !t.IsInterface && iIecType.IsAssignableFrom(t)),
                "IecImplType (implements IIECPOUCore)");
            var iecFields = map.IecImplType.GetFields(AllDeclared);
            map.IecUtmField = RequireSingle(iecFields.Where(f => f.FieldType.Name == "UserTypeManager"), "IecImpl.Utm");
            map.IecPmField = RequireSingle(iecFields.Where(f => f.FieldType.Name == "POUManager"), "IecImpl.Pm");
            map.IecGvtmField = RequireSingle(iecFields.Where(f => f.FieldType.Name == "GlobalVarTableManager"), "IecImpl.Gvtm");

            // Dav: field on IecImpl whose type has a List<IecLib> where IecLib has List<UserStructTypeTable> & List<IPOU>
            map.IecDavField = RequireSingle(iecFields.Where(f => {
                if (f.IsStatic || f.FieldType.IsPrimitive || f.FieldType == typeof(string)) return false;
                var dfs = f.FieldType.GetFields(AllDeclared);
                return dfs.Any(df => {
                    if (!df.FieldType.IsGenericType || df.FieldType.GetGenericTypeDefinition() != typeof(List<>)) return false;
                    var elem = df.FieldType.GetGenericArguments()[0];
                    var efs = elem.GetFields(AllDeclared);
                    return efs.Any(ef => ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) && ef.FieldType.GetGenericArguments()[0].Name == "UserStructTypeTable") &&
                           efs.Any(ef => ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) && ef.FieldType.GetGenericArguments()[0].Name == "IPOU");
                });
            }), "IecImpl.Dav");

            var davType = map.IecDavField.FieldType;
            var davFields = davType.GetFields(AllDeclared);
            map.DavLibsField = RequireSingle(davFields.Where(df => {
                if (!df.FieldType.IsGenericType || df.FieldType.GetGenericTypeDefinition() != typeof(List<>)) return false;
                var elem = df.FieldType.GetGenericArguments()[0];
                var efs = elem.GetFields(AllDeclared);
                return efs.Any(ef => ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) && ef.FieldType.GetGenericArguments()[0].Name == "UserStructTypeTable") &&
                       efs.Any(ef => ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) && ef.FieldType.GetGenericArguments()[0].Name == "IPOU");
            }), "Dav.Libs");

            var iecLibType = map.DavLibsField.FieldType.GetGenericArguments()[0];
            var libFields = iecLibType.GetFields(AllDeclared);
            map.LibTypeTablesField = RequireSingle(libFields.Where(ef =>
                ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                ef.FieldType.GetGenericArguments()[0].Name == "UserStructTypeTable"), "IecLib.TypeTables");
            map.LibPousField = RequireSingle(libFields.Where(ef =>
                ef.FieldType.IsGenericType && ef.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                ef.FieldType.GetGenericArguments()[0].Name == "IPOU"), "IecLib.Pous");
            map.LibRootFolderField = libFields.FirstOrDefault(ef =>
                !ef.IsStatic && !ef.FieldType.IsPrimitive && !ef.FieldType.IsGenericType &&
                ef.FieldType.GetFields(AllDeclared).Any(ff =>
                    ff.FieldType.IsGenericType && ff.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                    ff.FieldType.GetGenericArguments()[0].Name == "IPOU"));
            if (map.LibRootFolderField != null)
            {
                map.FolderPousField = RequireSingle(map.LibRootFolderField.FieldType.GetFields(AllDeclared).Where(ff =>
                    ff.FieldType.IsGenericType && ff.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                    ff.FieldType.GetGenericArguments()[0].Name == "IPOU"), "RootFolder.Pous");
            }

            // SysLibMgr: field on Dav whose type has method IecLib(string)
            map.DavSysLibMgrField = davFields.FirstOrDefault(df =>
                !df.IsStatic && !df.FieldType.IsPrimitive &&
                df.FieldType.GetMethods(AllDeclared).Any(m =>
                    !m.IsStatic && m.ReturnType == iecLibType && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)));
            if (map.DavSysLibMgrField != null)
            {
                var smt = map.DavSysLibMgrField.FieldType;
                map.SysLibMgrFindMethod = smt.GetMethods(AllDeclared).FirstOrDefault(m =>
                    !m.IsStatic && m.ReturnType == iecLibType && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
                map.SysLibMgrInitMethod = smt.GetMethods(AllDeclared).FirstOrDefault(m =>
                    !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(void) && m.GetParameters().Length == 0);
            }

            // SyncSymbolTablesMethod: static void(PlcType) inside the IEC bridge helper class (which also has static void(PLCSymbolManger) methods)
            map.SysLibHelperType = types.FirstOrDefault(t =>
                t.GetMethods(AllDeclared).Any(m => m.IsStatic && m.ReturnType == typeof(void) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == map.PlcType) &&
                t.GetMethods(AllDeclared).Any(m => m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "PLCSymbolManger"));
            map.SyncSymbolTablesMethod = map.SysLibHelperType?.GetMethods(AllDeclared)
                .FirstOrDefault(m => m.IsStatic && m.ReturnType == typeof(void) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == map.PlcType);

            // StructTableModifyEventField
            var utTableType = map.LibTypeTablesField.FieldType.GetGenericArguments()[0];
            map.StructTableModifyEventField = utTableType.GetFields(AllDeclared).FirstOrDefault(f => f.FieldType.Name == "IECDataModifyEvent");

            // 8. Ladder hierarchy: Plc -> LadMgr -> List<LadMod> -> (LadGrid, IlObj)
            Func<Type, bool> isLadModType = t =>
                !t.IsPrimitive && t.GetFields(AllDeclared).Any(mf =>
                    !mf.IsStatic && mf.FieldType.GetMethods(AllDeclared).Any(gm =>
                        gm.ReturnType.Name == "LadNode" && gm.GetParameters().Length == 2 &&
                        gm.GetParameters()[0].ParameterType == typeof(int) && gm.GetParameters()[1].ParameterType == typeof(int)));

            map.PlcLadMgrField = RequireSingle(plcFields.Where(f => {
                if (f.IsStatic || f.FieldType.IsPrimitive) return false;
                return f.FieldType.GetFields(AllDeclared).Any(lf =>
                    !lf.IsStatic && lf.FieldType.IsGenericType && lf.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                    isLadModType(lf.FieldType.GetGenericArguments()[0]));
            }), "Plc.LadMgr");
            map.LadMgrType = map.PlcLadMgrField.FieldType;

            map.LadMgrCheckAllMethod = map.LadMgrType.GetMethods(AllDeclared)
                .FirstOrDefault(m => !m.IsStatic && m.ReturnType.Name == "ErrCodeEnum" && m.GetParameters().Length == 0);
            map.LadMgrCheckPlcMethod = map.LadMgrType.GetMethods(AllDeclared)
                .FirstOrDefault(m => !m.IsStatic && m.ReturnType.Name == "ErrCodeEnum" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == map.PlcType);

            map.LadMgrModListField = RequireSingle(
                map.LadMgrType.GetFields(AllDeclared).Where(f =>
                    !f.IsStatic && f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(List<>) &&
                    isLadModType(f.FieldType.GetGenericArguments()[0])),
                "LadMgr.ModList");
            map.LadModType = map.LadMgrModListField.FieldType.GetGenericArguments()[0];

            map.PlcActiveLadModField = plcFields.FirstOrDefault(f => !f.IsStatic && f.FieldType == map.LadModType);

            var modFields = map.LadModType.GetFields(AllDeclared);
            map.LadModGridField = RequireSingle(modFields.Where(f =>
                !f.IsStatic && f.FieldType.GetMethods(AllDeclared).Any(m =>
                    m.ReturnType.Name == "LadNode" && m.GetParameters().Length == 2 &&
                    m.GetParameters()[0].ParameterType == typeof(int) && m.GetParameters()[1].ParameterType == typeof(int))),
                "LadMod.Grid");
            map.LadGridType = map.LadModGridField.FieldType;

            map.LadModIlField = RequireSingle(modFields.Where(f =>
                !f.IsStatic && f.FieldType.GetMethods(AllDeclared).Any(m =>
                    m.ReturnType == typeof(bool) && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == map.LadGridType)),
                "LadMod.IlObj");
            map.IlObjType = map.LadModIlField.FieldType;

            // Caption (first string field on LadMod) and GraphicFlag (last bool field on LadMod)
            var modStrFields = modFields.Where(f => !f.IsStatic && f.FieldType == typeof(string)).ToArray();
            if (modStrFields.Length > 0) map.LadModCaptionField = modStrFields[0];
            var modBoolFields = modFields.Where(f => !f.IsStatic && f.FieldType == typeof(bool)).ToArray();
            if (modBoolFields.Length > 0) map.LadModGraphicFlagField = modBoolFields[modBoolFields.Length - 1];

            // LadGrid methods
            var gridMethods = map.LadGridType.GetMethods(AllDeclared);
            map.LadGridSerializeMethod = RequireSingle(
                gridMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(string) && m.GetParameters().Length == 0),
                "LadGrid.Serialize()");
            map.LadGridGetNodeMethod = RequireSingle(
                gridMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType.Name == "LadNode" &&
                    m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(int) && m.GetParameters()[1].ParameterType == typeof(int)),
                "LadGrid.GetNode(int, int)");
            map.LadGridSetNodeMethod = RequireSingle(
                gridMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(void) &&
                    m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType == typeof(int) &&
                    m.GetParameters()[1].ParameterType == typeof(int) && m.GetParameters()[2].ParameterType == typeof(string)),
                "LadGrid.SetNode(int, int, string)");
            map.LadGridToIlMethod = RequireSingle(
                gridMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) &&
                    m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == map.IlObjType),
                "LadGrid.ToIl(IlObj, List<>, ref string, ref Dict)");
            var setRowsCandidates = gridMethods.Where(m => !m.IsStatic && m.IsSpecialName && m.ReturnType == typeof(void) &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int)).ToList();
            if (setRowsCandidates.Count == 0)
                throw new InvalidOperationException("XdpSymbolMap failed to locate LadGrid.SetRows(int) [SpecialName]");
            // Among the two SpecialName void(int) setters on LadGrid (Cols vs Rows), SetRows has more local variables (5 vs 4) and appears last.
            map.LadGridSetRowsMethod = setRowsCandidates.Count == 1
                ? setRowsCandidates[0]
                : setRowsCandidates.OrderByDescending(m => m.GetMethodBody()?.LocalVariables.Count ?? 0).First();

            // Resolve LadGrid.ActiveRows from IL of LadGridSetRowsMethod (exact backing int field)
            var setRowsFieldRefs = FindInstanceFieldRefsInIl(map.LadGridSetRowsMethod, map.LadGridType, typeof(int));
            var gridIntFields = map.LadGridType.GetFields(AllDeclared).Where(f => !f.IsStatic && f.FieldType == typeof(int)).ToArray();
            map.LadGridActiveRowsField = setRowsFieldRefs.FirstOrDefault() ?? (gridIntFields.Length > 0 ? gridIntFields[gridIntFields.Length - 1] : null);

            // IlObj methods
            var ilMethods = map.IlObjType.GetMethods(AllDeclared);
            map.IlObjSetTextMethod = RequireSingle(
                ilMethods.Where(m => !m.IsStatic && m.IsSpecialName && m.ReturnType == typeof(void) &&
                    m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)),
                "IlObj.SetText(string) [SpecialName]");
            map.IlObjCheckMethod = RequireSingle(
                ilMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType.Name == "ErrCodeEnum" && m.GetParameters().Length == 0),
                "IlObj.Check()");
            var countProp = map.IlObjType.GetProperty("Count", AllDeclared);
            map.IlObjCountMethod = countProp?.GetMethod ?? RequireSingle(
                ilMethods.Where(m => !m.IsStatic && m.IsSpecialName && m.ReturnType == typeof(int) && m.GetParameters().Length == 0),
                "IlObj.Count");
            map.IlObjGetNodeMethod = RequireSingle(
                ilMethods.Where(m => !m.IsStatic && m.IsSpecialName && m.ReturnType.Name == "LadNode" &&
                    m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int)),
                "IlObj.GetNode(int) [SpecialName]");
            map.IlObjToLadderMethod = RequireSingle(
                ilMethods.Where(m => !m.IsStatic && !m.IsSpecialName && m.ReturnType == typeof(bool) &&
                    m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == map.LadGridType),
                "IlObj.ToLadder(LadGrid, List<>)");

            // LadCell (LadNode) fields
            var cellType = map.LadGridGetNodeMethod.ReturnType;
            var cellFields = cellType.GetFields(AllDeclared);
            map.CellClassicNodeField = RequireSingle(cellFields.Where(f => f.FieldType.Name == "Dll_ClassicNode"), "LadNode.ClassicNode");
            map.CellPouNodeField = RequireSingle(cellFields.Where(f => f.FieldType.Name == "Dll_POUNode"), "LadNode.PouNode");

            // Record concise diagnostics
            map.Diagnostics["PlcType"] = map.PlcType.FullName;
            map.Diagnostics["ProjectType"] = map.ProjectType.FullName;
            map.Diagnostics["EntryRegistrationType"] = map.EntryRegistrationType.FullName;
            map.Diagnostics["SaveClosureType"] = map.SaveClosureType.FullName;
            map.Diagnostics["PrjTmpDirField"] = map.PrjTmpDirField?.Name ?? "null";
            map.Diagnostics["PrjCurrentPathField"] = map.PrjCurrentPathField?.Name ?? "null";
            map.Diagnostics["LadGridActiveRowsField"] = map.LadGridActiveRowsField?.Name ?? "null";
            map.Diagnostics["LadGridSetRowsMethod"] = map.LadGridSetRowsMethod.Name;
            map.Diagnostics["IlObjSetTextMethod"] = map.IlObjSetTextMethod.Name;
            map.Diagnostics["IlObjToLadderMethod"] = map.IlObjToLadderMethod.Name;
            map.Diagnostics["SyncSymbolTablesMethod"] = map.SyncSymbolTablesMethod != null ? (map.SysLibHelperType.FullName + "." + map.SyncSymbolTablesMethod.Name) : "null";

            return map;
        }

        private static Type[] SafeGetTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).ToArray(); }
        }

        private static bool IsGenericListOf(Type candidate, Type elemType)
        {
            return candidate.IsGenericType &&
                   candidate.GetGenericTypeDefinition() == typeof(List<>) &&
                   candidate.GetGenericArguments()[0] == elemType;
        }

        private static T RequireSingle<T>(IEnumerable<T> items, string role)
        {
            var list = items.ToList();
            if (list.Count == 0)
                throw new InvalidOperationException($"XdpSymbolMap failed to locate required XDPPro symbol: {role}");
            if (list.Count > 1)
                throw new InvalidOperationException($"XdpSymbolMap found ambiguous matches ({list.Count}) for {role}: {string.Join(", ", list)}");
            return list[0];
        }

        private static List<FieldInfo> FindStaticFieldRefsInIl(MethodInfo method, Type declaringType, Type fieldType)
        {
            return FindFieldRefsInIl(method, declaringType, fieldType, wantStatic: true);
        }

        private static List<FieldInfo> FindInstanceFieldRefsInIl(MethodInfo method, Type declaringType, Type fieldType)
        {
            return FindFieldRefsInIl(method, declaringType, fieldType, wantStatic: false);
        }

        /// <summary>
        /// Scans IL for ldfld(0x7B)/stfld(0x7D)/ldsfld(0x7E)/stsfld(0x80) 4-byte metadata tokens
        /// and resolves fields matching declaringType + fieldType.
        /// </summary>
        private static List<FieldInfo> FindFieldRefsInIl(MethodInfo method, Type declaringType, Type fieldType, bool wantStatic)
        {
            var result = new List<FieldInfo>();
            try
            {
                var body = method.GetMethodBody();
                var il = body?.GetILAsByteArray();
                if (il == null || il.Length < 5) return result;
                var mod = method.Module;
                byte opLd = wantStatic ? (byte)0x7E : (byte)0x7B;
                byte opSt = wantStatic ? (byte)0x80 : (byte)0x7D;

                for (int i = 0; i <= il.Length - 5; i++)
                {
                    if (il[i] == opLd || il[i] == opSt)
                    {
                        int token = BitConverter.ToInt32(il, i + 1);
                        if ((token & 0xFF000000) == 0x04000000) // FieldDef metadata token
                        {
                            try
                            {
                                var fi = mod.ResolveField(token);
                                if (fi != null && fi.DeclaringType == declaringType && fi.FieldType == fieldType && !result.Contains(fi))
                                    result.Add(fi);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            return result;
        }
    }
}
