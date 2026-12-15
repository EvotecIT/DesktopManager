using System;
using System.Linq;
using System.Reflection;

namespace DesktopManager;

internal sealed partial class UiAutomationControlService {
    private bool TryPatternAction(object element, string patternTypeName, string methodName, params object[] parameters) {
        return TryPatternAction(element, patternTypeName, methodName, mutation: false, beforeDispatch: null, parameters: parameters);
    }

    private bool TryPatternMutation(object element, string patternTypeName, string methodName, params object[] parameters) {
        return TryPatternAction(element, patternTypeName, methodName, mutation: true, beforeDispatch: null, parameters: parameters);
    }

    private bool TryPatternAction(
        object element,
        string patternTypeName,
        string methodName,
        bool mutation,
        Func<bool>? beforeDispatch,
        params object[] parameters) {
#if NET8_0_OR_GREATER
        var type = ResolveAutomationType(patternTypeName);
        UiaPattern? pattern = type == null ? null : GetCurrentPattern(element, type) as UiaPattern;
        if (pattern == null) { return false; }
        if (beforeDispatch?.Invoke() == false) {
            return false;
        }
        try {
            switch (methodName) {
                case "Invoke": pattern.Invoke(); break;
                case "Select": pattern.Select(); break;
                case "Toggle": pattern.Toggle(); break;
                case "Expand": pattern.Expand(); break;
                case "Collapse": pattern.Collapse(); break;
                case "ScrollIntoView": pattern.ScrollIntoView(); break;
                case "DoDefaultAction": pattern.DoDefaultAction(); break;
                case "SetValue": pattern.SetValue((string)parameters[0]); break;
                default: return false;
            }
            return true;
        } catch (Exception ex) {
            if (mutation) { throw new UiAutomationMutationOutcomeUnknownException(patternTypeName, methodName, ex); }
            return false;
        }
#else
        var patternType = ResolveAutomationType(patternTypeName, throwOnError: false);
        if (patternType == null) {
            return false;
        }

        object? pattern = GetCurrentPattern(element, patternType);
        if (pattern == null) {
            return false;
        }

        MethodInfo? method = pattern.GetType().GetMethod(methodName, parameters.Select(parameter => parameter.GetType()).ToArray());
        if (method == null) {
            return false;
        }

        if (mutation) {
            if (beforeDispatch?.Invoke() == false) {
                return false;
            }
            InvokeProviderMutation(pattern, method, parameters, patternTypeName, methodName);
            return true;
        }

        try {
            method.Invoke(pattern, parameters);
            return true;
        } catch {
            return false;
        }
    #endif
    }

    internal static void InvokeProviderMutation(
        object pattern,
        MethodInfo method,
        object[] parameters,
        string patternTypeName,
        string methodName) {
        try {
            method.Invoke(pattern, parameters);
        } catch (Exception ex) {
            Exception providerException = ex is TargetInvocationException invocationException && invocationException.InnerException != null
                ? invocationException.InnerException
                : ex;
            throw new UiAutomationMutationOutcomeUnknownException(patternTypeName, methodName, providerException);
        }
    }
}

/// <summary>
/// Indicates that a UI Automation provider threw after a mutation invocation began, so the resulting state cannot be known safely.
/// </summary>
internal sealed class UiAutomationMutationOutcomeUnknownException : InvalidOperationException {
    internal UiAutomationMutationOutcomeUnknownException(string patternTypeName, string methodName, Exception innerException)
        : base($"UI Automation mutation {patternTypeName}.{methodName} failed after invocation began; its outcome is unknown.", innerException) {
    }
}
