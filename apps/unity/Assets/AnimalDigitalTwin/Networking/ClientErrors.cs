using System;
using UnityEngine;

namespace AnimalTwin
{
    public static class ClientErrors
    {
        static readonly object DisplayText = new object();

        // Keep the exception type for callers that handle it. Only messages written
        // for the UI get this marker; framework and server messages stay out of it.
        internal static T ForUser<T>(T error) where T : Exception
        {
            error.Data[DisplayText] = error.Message;
            return error;
        }

        public static string ForDisplay(Exception error, string fallback)
        {
            if (error is WorldConflictException) return error.Message;
            if (error.Data[DisplayText] is string message) return message;
            if (error is OperationCanceledException) return "操作已取消。";
            Debug.LogWarning("[AnimalTwin] " + error.GetType().Name + "\n" + error.StackTrace);
            return fallback;
        }

        public static string RequestFailure(long httpCode, bool signingIn)
        {
            if (httpCode <= 0) return "无法连接服务器，请检查网络和服务器地址，确认服务已启动后重试。";
            string advice;
            switch (httpCode)
            {
                case 400: case 422: advice = "提交的信息无效，请检查后重试。"; break;
                case 401: advice = signingIn ? "邮箱或密码有误，请重新输入。" : "登录已过期，请重新登录。"; break;
                case 403: advice = "当前账户没有执行此操作的权限。"; break;
                case 404: advice = "找不到所需的资源，请刷新宠物列表并检查工作室里的发布状态。"; break;
                case 408: case 504: advice = "服务器响应超时，请稍后重试。"; break;
                case 409: advice = "数据状态已改变，请刷新后重试。"; break;
                case 413: advice = "提交的数据超过服务器大小限制。"; break;
                case 429: advice = "请求过于频繁，请稍后重试。"; break;
                case 502: case 503: advice = "服务暂时无法响应，请稍后重试。"; break;
                default: advice = httpCode >= 500 ? "服务器处理请求时出错，请稍后重试。" : "请求未完成，请检查服务器地址后重试。"; break;
            }
            return advice + "（状态码 " + httpCode + "）";
        }
    }
}
