namespace Parergon.App.Models.Diagnostics;

/// <summary>
/// 诊断事件分类：区分高频界面字段输入校验与真实业务阻断/管线执行异常。
/// </summary>
public enum DiagnosticCategory
{
    /// <summary>用户输入非法配置值触发的即时校验提示（默认仅界面提示，不作为异常落盘）。</summary>
    InputValidation,

    /// <summary>可恢复的业务冲突、受限操作或降级警告。</summary>
    OperationWarning,

    /// <summary>预览渲染、批量导出、文件读写或契约解析等真实执行失败。</summary>
    ExecutionError,

    /// <summary>应用生命周期、配置变更、阶段性能与未捕获崩溃等后台运行日志（不上浮状态栏报错槽）。</summary>
    RuntimeLog,
}
