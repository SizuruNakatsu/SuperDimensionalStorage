namespace SuperDimensionalStorage
{
    /// <summary>
    /// 契约层 SDS_Log 的唯一 sink 实现：把契约程序集的日志转发到 SDS_DiagImpl，
    /// 由本程序集统一落 Verse.Log。除本程序集外任何 DLL 都不得直接调用 Log。
    /// </summary>
    internal sealed class SDS_LogSinkImpl : ISDS_LogSink
    {
        internal static readonly SDS_LogSinkImpl Instance = new SDS_LogSinkImpl();

        void ISDS_LogSink.Message(string message)
        {
            SDS_DiagImpl.Message(message);
        }

        void ISDS_LogSink.Warning(string message)
        {
            SDS_DiagImpl.Warning(message);
        }

        void ISDS_LogSink.WarningOnce(string message, int key)
        {
            SDS_DiagImpl.WarningOnce(message, key);
        }

        void ISDS_LogSink.Error(string message)
        {
            SDS_DiagImpl.Error(message);
        }

        void ISDS_LogSink.ErrorOnce(string message, int key)
        {
            SDS_DiagImpl.EmitErrorOnce(message, key);
        }
    }
}
