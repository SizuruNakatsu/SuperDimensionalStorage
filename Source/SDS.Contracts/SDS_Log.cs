namespace SuperDimensionalStorage
{
    /// <summary>
    /// 日志落点的唯一实现契约：Verse.Log 只允许 SDS.Diag 直接调用；
    /// 契约层没有 Diag 引用，因此把调用转发给 SDS.Diag 启动时注入的 sink。
    /// sink 未安装前的调用静默丢弃（不反向依赖 Diag，也不自行输出）。
    /// </summary>
    public interface ISDS_LogSink
    {
        void Message(string message);
        void Warning(string message);
        void WarningOnce(string message, int key);
        void Error(string message);
        void ErrorOnce(string message, int key);
    }

    /// <summary>
    /// 契约层日志转发门面。调用方自带完整行（含 [超维存储] 前缀），本类不加格式。
    /// 唯一实现见 SDS.Diag 的 SDS_LogSinkImpl。
    /// </summary>
    public static class SDS_Log
    {
        /// <summary>由 SDS.Diag 首次被访问时安装；未安装时所有调用静默丢弃。</summary>
        public static ISDS_LogSink Sink { get; set; }

        public static void Message(string message)
        {
            Sink?.Message(message);
        }

        public static void Warning(string message)
        {
            Sink?.Warning(message);
        }

        public static void WarningOnce(string message, int key)
        {
            Sink?.WarningOnce(message, key);
        }

        public static void Error(string message)
        {
            Sink?.Error(message);
        }

        public static void ErrorOnce(string message, int key)
        {
            Sink?.ErrorOnce(message, key);
        }
    }
}
