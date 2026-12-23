using System.Text.Json;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using OpenAI.Chat;

// 1. Configuration (endpoint + deployment from user-secrets; no key needed)
var config = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .Build();

string endpoint = config["AzureOpenAI:Endpoint"] ?? throw new InvalidOperationException("Missing AzureOpenAI:Endpoint");
string deployment = config["AzureOpenAI:Deployment"] ?? throw new InvalidOperationException("Missing AzureOpenAI:Deployment");

var azureClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential());
ChatClient chatClient = azureClient.GetChatClient(deployment);

// 2. Fake data (replaced by a real SMMS API call in a later step)
var pendingDues = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
{
    ["A-101"] = 4500m,
    ["A-102"] = 0m,
    ["B-201"] = 12750m
};

// 3. The C# method the model can ask us to run
string GetPendingDues(string? flat)
{
    flat = flat?.Trim();
    if (string.IsNullOrEmpty(flat) || !pendingDues.TryGetValue(flat, out var amount))
        return JsonSerializer.Serialize(new { error = $"Flat '{flat}' not found" });

    Console.WriteLine($"   [tool executed] GetPendingDues({flat})");
    return JsonSerializer.Serialize(new { flat, pendingAmountInr = amount });
}

// 4. The tool description the model reads (name, purpose, parameter schema)
ChatTool pendingDuesTool = ChatTool.CreateFunctionTool(
    functionName: "get_pending_dues",
    functionDescription: "Gets the pending maintenance dues in INR for one flat of the housing society.",
    functionParameters: BinaryData.FromString("""
    {
        "type": "object",
        "properties": {
            "flat": { "type": "string", "description": "Flat number, for example A-101" }
        },
        "required": ["flat"]
    }
    """));

var options = new ChatCompletionOptions { Temperature = 0 };
options.Tools.Add(pendingDuesTool);

// 5. Conversation
Console.Write("Ask a question: ");
string question = Console.ReadLine() ?? "How much does A-101 owe?";

List<ChatMessage> messages =
[
    new SystemChatMessage("You are an assistant for a housing society management system. " +
                          "Use the provided tools for any society data. Never guess amounts. Answer briefly."),
    new UserChatMessage(question)
];

// 6. The tool-calling loop, with a safety limit
const int MaxIterations = 5;

for (int i = 0; i < MaxIterations; i++)
{
    ChatCompletion completion = await chatClient.CompleteChatAsync(messages, options);

    switch (completion.FinishReason)
    {
        case ChatFinishReason.Stop:
            Console.WriteLine();
            Console.WriteLine(completion.Content[0].Text);
            return;

        case ChatFinishReason.ToolCalls:
            // The assistant message (with its tool calls) must be added before the tool results
            messages.Add(new AssistantChatMessage(completion));

            foreach (ChatToolCall toolCall in completion.ToolCalls)
            {
                Console.WriteLine($"-> Model asked for: {toolCall.FunctionName}({toolCall.FunctionArguments})");

                string result;
                if (toolCall.FunctionName == "get_pending_dues")
                {
                    using JsonDocument argsDoc = JsonDocument.Parse(toolCall.FunctionArguments);
                    string? flat = argsDoc.RootElement.TryGetProperty("flat", out var f) ? f.GetString() : null;
                    result = GetPendingDues(flat);
                }
                else
                {
                    result = JsonSerializer.Serialize(new { error = $"Unknown tool {toolCall.FunctionName}" });
                }

                messages.Add(new ToolChatMessage(toolCall.Id, result));
            }
            break;

        default:
            throw new InvalidOperationException($"Unexpected finish reason: {completion.FinishReason}");
    }
}

Console.WriteLine("Stopped: reached the maximum number of tool-call rounds.");