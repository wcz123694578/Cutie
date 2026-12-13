using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Cutie.Contracts;
using Cutie.Models;

namespace Cutie
{
    public sealed class McpHttpServer
    {
        private readonly HttpListener _listener;
        private static readonly Lazy<IReadOnlyDictionary<string, ToolRegistration>> _toolRegistrations =
            ToolRegistry.Tools;
        private CancellationTokenSource _cts;

        public event EventHandler<McpToolCalledEventArgs> ToolCalled;

        public McpHttpServer(string prefix)
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add(prefix);
        }

        public void Start()
        {
            if (_listener.IsListening)
                return;

            _cts = new CancellationTokenSource();

            _listener.Start();

            Task.Run(() => ListenLoop(_cts.Token));
        }

        public void Stop()
        {
            _cts?.Cancel();

            if (_listener.IsListening)
                _listener.Stop();
        }

        private async Task ListenLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                HttpListenerContext context;

                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch
                {
                    if (token.IsCancellationRequested)
                        break;

                    continue;
                }

                _ = Task.Run(() => HandleRequest(context));
            }
        }

        private async Task HandleRequest(HttpListenerContext context)
        {
            McpRequest request = null;
            try
            {
                if (context.Request.HttpMethod != "POST")
                {
                    context.Response.StatusCode = 405;
                    context.Response.Close();
                    return;
                }

                string body;

                using (var reader = new StreamReader(
                    context.Request.InputStream,
                    context.Request.ContentEncoding))
                {
                    body = await reader.ReadToEndAsync();
                }

                request = JsonConvert.DeserializeObject<McpRequest>(body);

                var toolName = request?.method == "tools/call"
                    ? request.@params?["name"]?.ToString()
                    : null;
                ToolCalled?.Invoke(this, new McpToolCalledEventArgs
                {
                    Message = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {request?.method ?? "invalid_request"}" +
                        (string.IsNullOrWhiteSpace(toolName) ? string.Empty : ": " + toolName)
                });

                if (request?.id == null &&
                    !string.IsNullOrEmpty(request?.method))
                {
                    context.Response.StatusCode = 202;
                    context.Response.Close();
                    return;
                }

                var response = await HandleMcpRequest(request);

                if (response.result is PreviewResult)
                {
                    context.Response.ContentType = "application/json";
                    context.Response.SendChunked = true;
                    using (var writer = new StreamWriter(context.Response.OutputStream, new UTF8Encoding(false), 16384, true))
                    using (var jsonWriter = new JsonTextWriter(writer))
                        JsonSerializer.CreateDefault().Serialize(jsonWriter, response);
                    context.Response.Close();
                    return;
                }

                var json =
                    JsonConvert.SerializeObject(response);

                var bytes =
                    Encoding.UTF8.GetBytes(json);

                context.Response.StatusCode = 200;
                context.Response.ContentType =
                    "application/json";

                context.Response.ContentEncoding =
                    Encoding.UTF8;

                context.Response.ContentLength64 =
                    bytes.Length;

                await context.Response.OutputStream.WriteAsync(
                    bytes,
                    0,
                    bytes.Length);

                context.Response.Close();
            }
            catch (Exception ex)
            {
                try
                {
                    var response = new McpResponse
                    {
                        id = request?.id,
                        error = new McpError
                        {
                            code = -32603,
                            message = "Internal error",
                            data = new { type = ex.GetType().Name, message = ex.Message }
                        }
                    };
                    var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(response));
                    context.Response.StatusCode = 500;
                    context.Response.ContentType = "application/json";
                    context.Response.ContentEncoding = Encoding.UTF8;
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(
                        bytes,
                        0,
                        bytes.Length);

                    context.Response.Close();
                }
                catch
                {
                }
            }
        }

        private Task<McpResponse> HandleMcpRequest(
            McpRequest request)
        {
            switch (request.method)
            {
                case "initialize":
                    return Task.FromResult(
                        HandleInitialize(request));

                case "tools/list":
                    return Task.FromResult(
                        HandleToolsList(request));

                case "tools/call":
                    return HandleToolsCall(request);

                default:
                    return Task.FromResult(new McpResponse
                    {
                        id = request.id,
                        error = new McpError
                        {
                            code = -32601,
                            message = "Method not found"
                        }
                    });
            }
        }

        private McpResponse HandleInitialize(
            McpRequest request)
        {
            return new McpResponse
            {
                id = request.id,

                result = new
                {
                    protocolVersion = "2025-11-25",

                    capabilities = new
                    {
                        tools = new
                        {
                            listChanged = false
                        }
                    },

                    serverInfo = new
                    {
                        name = "VegasMcp",
                        version = "0.1.0"
                    }
                }
            };
        }

        private McpResponse HandleToolsList(
            McpRequest request)
        {
            return new McpResponse
            {
                id = request.id,

                result = new
                {
                    tools = _toolRegistrations.Value.Values
                        .Select(tool => new
                        {
                            name = tool.Name,
                            description = tool.Description,
                            inputSchema = tool.InputSchema
                        })
                        .ToArray()
                }
            };
        }

        private async Task<McpResponse> HandleToolsCall(
            McpRequest request)
        {
            var name =
                request.@params?["name"]?.ToString();

            if (!string.IsNullOrWhiteSpace(name) &&
                _toolRegistrations.Value.TryGetValue(name, out var tool))
            {
                object result;
                try
                {
                    result = await ToolExecutor.ExecuteAsync(tool, GetToolArguments(request));
                    if (result is PreviewResult preview)
                        return new McpResponse { id = request.id, result = preview };
                }
                catch (Exception ex)
                {
                    var cause = ex is TargetInvocationException invocation && invocation.InnerException != null
                        ? invocation.InnerException
                        : ex;
                    return new McpResponse
                    {
                        id = request.id,
                        result = new
                        {
                            content = new[] { new { type = "text", text = cause.Message } },
                            structuredContent = new
                            {
                                error = DescribeToolError(cause)
                            },
                            isError = true
                        }
                    };
                }

                return new McpResponse
                {
                    id = request.id,

                    result = new
                    {
                        content = new object[]
                        {
                        new
                        {
                            type = "text",
                            text = JsonConvert.SerializeObject(
                                result,
                                Formatting.Indented)
                        }
                        },

                        isError = result is BatchResult batch && batch.Status != "completed"
                    }
                };
            }

            return new McpResponse
            {
                id = request.id,

                error = new McpError
                {
                    code = -32602,
                    message = "Unknown tool"
                }
            };
        }

        private static JObject GetToolArguments(
            McpRequest request)
        {
            var arguments =
                request.@params?["arguments"] as JObject;

            if (arguments != null)
                return arguments;

            if (request.@params == null)
                return null;

            var fallbackArguments = new JObject();

            foreach (var property in request.@params.Properties())
            {
                if (!string.Equals(
                    property.Name,
                    "name",
                    StringComparison.OrdinalIgnoreCase))
                {
                    fallbackArguments[property.Name] =
                        property.Value;
                }
            }

            return fallbackArguments.HasValues
                ? fallbackArguments
                : null;
        }

        private static object DescribeToolError(Exception exception)
        {
            var argument = exception as ArgumentException;
            return new
            {
                code = ToolErrorCode(exception),
                type = exception.GetType().Name,
                message = exception.Message,
                parameterName = argument?.ParamName
            };
        }

        private static string ToolErrorCode(Exception exception)
        {
            if (exception is ArgumentOutOfRangeException) return "argument_out_of_range";
            if (exception is ArgumentException) return "invalid_argument";
            if (exception is InvalidOperationException) return "invalid_operation";
            if (exception is System.IO.IOException) return "io_error";
            return "tool_execution_failed";
        }


    }
}
