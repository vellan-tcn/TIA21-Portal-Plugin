using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetIoChannelSignalTypes"), Description("[L2][Hardware] Read the analog signal form (measurement type and measuring range) of an IO module's channels. This is the '4-20mA / 0-10V' setting, and reading it is fully supported. Channel parameters live on DeviceItem.Channels, one level below the module attribute layer, so the generic reflection tools cannot reach them; use this tool instead. deviceItemPath must come from GetProjectTree/GetDeviceItemTree and must NOT contain a rack name. The module shell path is enough; sub items are searched automatically. Returns OperatingType and OperatingRange per channel as NUMERIC enum strings, not enum names (verified on AI 16xI BA: OperatingType='3' means Current4WireTransducer, OperatingRange='17' means PlusMinus20mA). Set includeAttributeNames=true to dump the full attribute list of a channel. IMPORTANT: channel attribute sets are module-family dependent, and Openness decides per family which attributes an instance exposes even though the .NET type is always Siemens.Engineering.HW.Channel. On S7-1200 SM 12xx analog modules (verified on SM 1231 AI8, 6ES7 231-4HF32-0XB0/V2.0) a channel exposes ONLY ChannelAddress, ChannelWidth, IoType, Number, Type - all AccessMode=Read - so OperatingType and OperatingRange come back as EMPTY STRINGS because those attributes do not exist there at all. Measuring type, measuring range, smoothing, integration time and the diagnostics enables of such modules are outside the Openness object model entirely; read them from the TIA Portal GUI. See pitfalls 6.11 (ET200MP: readable but read-only), 6.11b (S7-1200: not present at all) and 6.11c (side-by-side comparison of the two branches).")]
        public static ResponseMessage GetIoChannelSignalTypes(
            [Description("deviceItemPath: real module path resolved from GetProjectTree/GetDeviceItemTree, e.g. 'ET200MP_1/AI8xU_Test' or 'PLC_1215C/AI 2\\u002FAQ 2_1'. Never include a rack name such as 'Rack_0'.")] string deviceItemPath,
            [Description("channelNumber: optional zero-based channel to return. When omitted all channels are returned.")] int? channelNumber = null,
            [Description("includeAttributeNames: also return the full attribute name list of each channel, for diagnosing modules whose parameters differ from the manual. Default false.")] bool includeAttributeNames = false)
        {
            try
            {
                var result = Portal.GetIoChannelSignalTypes(deviceItemPath, channelNumber, includeAttributeNames);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to get IO channel signal types: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetIoChannelSignalType"), Description("[L2][Hardware][DIAGNOSTIC ONLY - WRITE IS NOT SUPPORTED BY OPENNESS V21] Attempt to set the analog signal form of one IO module channel. Two verified failure modes, distinguished by the exception text: (1) READ-ONLY - on ET200MP AI 16xI BA the attributes exist and are readable but report AccessMode=Read and expose no setter, so the error is \"'set_OperatingRange' is not supported by type 'Siemens.Engineering.HW.Channel'\" WITH the set_ prefix; (2) ABSENT - on S7-1200 SM 12xx (verified on SM 1231 AI8) the attributes do not exist at all, reads return empty strings, and the error is \"'OperatingType' is not supported by type ...\" WITHOUT the set_ prefix. The returned writeResults carry an accessMode field per attribute ('Read' for case 1, empty for case 2) and the meta.hint now names which case you hit. A third, caller-side trap can mask both of them: an unrecognized operatingType/operatingRange name is passed through unchanged, so the reported error becomes a type-coercion failure such as \"Coercion of 'Current' to UInt64 failed\" instead of the real access restriction - when that happens the writeResults entry carries enumNameRecognized=false plus an enumHint listing every legal name, and you must fix the name and retry before drawing any conclusion about writability. In neither case will a different enum value, module or offline/online state make the write succeed. Keep this tool only to re-prove the limitation or to detect a future Openness version that lifts it. To actually switch a channel between current and voltage, use the TIA Portal GUI or import a prepared device configuration. See pitfalls 6.11 (ET200MP: readable but read-only), 6.11b (S7-1200: not present at all) and 6.11c (side-by-side comparison of the two branches).")]
        public static ResponseMessage SetIoChannelSignalType(
            [Description("deviceItemPath: real module path resolved from GetProjectTree/GetDeviceItemTree. Never include a rack name such as 'Rack_0'.")] string deviceItemPath,
            [Description("channelNumber: zero-based channel index, e.g. 0 for the first channel.")] int channelNumber,
            [Description("operatingType: measurement type enum name. Must be EXACTLY one of: Deactivated, Voltage, Current4WireTransducer, Current2WireTransducer, ThermalResistor4Wire, ThermalResistor3Wire, Thermocouple, Resistance, ThermalResistor2Wire. A raw numeric value is also accepted. Note there is no plain 'Current' - use Current4WireTransducer or Current2WireTransducer. An unrecognized name is passed through unchanged and produces a misleading type-coercion error instead of the real access restriction; when that happens the result carries enumNameRecognized=false plus an enumHint listing the legal names. Optional when only the range changes.")] string? operatingType = null,
            [Description("operatingRange: measuring range enum name. Must be EXACTLY one of: Deactivated, PlusMinus5V, Value1To5V, PlusMinus10V, Value0To20mA, Value4To20mA, PlusMinus20mA, Value150Ohm, Value300Ohm, Value600Ohm, Pt100Climatic, Pt100Standard, Ni100Climatic, Ni100Standard, Value0To10V. A raw numeric value is also accepted. Note the names are not written like '4-20mA'; the 4-20mA range is Value4To20mA. An unrecognized name is passed through unchanged and produces a misleading type-coercion error instead of the real access restriction; when that happens the result carries enumNameRecognized=false plus an enumHint listing the legal names. Optional when only the type changes.")] string? operatingRange = null,
            [Description("save: save the project after the write. Default true.")] bool save = true)
        {
            try
            {
                var result = Portal.SetIoChannelSignalType(deviceItemPath, channelNumber, operatingType, operatingRange, save);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set IO channel signal type: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
