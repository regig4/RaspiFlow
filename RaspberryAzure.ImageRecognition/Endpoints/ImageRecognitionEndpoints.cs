using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;
using RaspberryAzure.ImageRecognition.Services;

namespace RaspberryAzure.ImageRecognition.Endpoints;

public static class ImageRecognitionEndpoints
{
    public static void MapImageRecognitionEndpoints(this WebApplication app)
    {
        app.MapPost("/label-image", LabelImageHandler)
            .WithName("LabelImage")
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<SceneSnapshot>();

        app.MapPost("/query", QueryHandler)
            .WithName("Query");
    }

    private static async Task<IResult> LabelImageHandler(
        HttpRequest request,
        [FromKeyedServices("workflowAgent")] AIAgent workflowAgent,
        EmbeddingGenerator embeddingGenerator,
        HomeAssistantPublisher homeAssistant,
        SceneSnapshotDbContext dbContext)
    {
        if (!request.HasFormContentType)
            return Results.BadRequest("Expected multipart/form-data with an 'image' file.");

        var form = await request.ReadFormAsync();
        var file = form.Files["image"];

        if (file is null || file.Length == 0)
            return Results.BadRequest("No image file found in the 'image' field.");

        var camera = CameraName.Parse(form["camera"]);
        if (camera is null)
            return Results.BadRequest("The 'camera' field allows up to 20 characters: a-z, 0-9 and _.");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var imageBytes = ms.ToArray();

        // Each camera is compared only with its own previous photo.
        var lastImagePath = camera == CameraName.Default ? "last.jpg" : $"last-{camera}.jpg";
        if (File.Exists(lastImagePath))
        {
            var lastBytes = await File.ReadAllBytesAsync(lastImagePath);
            var diff = ImageComparer.ComputePixelDiff(lastBytes, imageBytes);
            if (diff < 0.05f)
            {
                await homeAssistant.PublishHeartbeatAsync(camera);
                return Results.Ok("No change detected (pixel diff)");
            }
        }

        var mediaType = file.ContentType switch
        {
            "image/png"  => "image/png",
            "image/webp" => "image/webp",
            "image/gif"  => "image/gif",
            _            => "image/jpeg"
        };

        var userMessage = new ChatMessage(ChatRole.User,
        [
            new DataContent(imageBytes, mediaType),
            new TextContent("Analyse this image carefully.")
        ]);

        var session  = await workflowAgent.CreateSessionAsync();
        var response = await workflowAgent.RunAsync(userMessage, session);

        string description = string.Empty;
        string tagsRaw     = string.Empty;
        string labelRaw    = string.Empty;

        foreach (var msg in response.Messages)
        {
            switch (msg.AuthorName)
            {
                case "DescriptionAgent": description = msg.Text?.Trim() ?? string.Empty; break;
                case "TagsAgent":        tagsRaw     = msg.Text?.Trim() ?? string.Empty; break;
                case "LabelAgent":       labelRaw    = msg.Text?.Trim() ?? string.Empty; break;
            }
        }

        // The workflow does not throw when Ollama is unreachable, it just returns no description.
        // Stop here, so that Home Assistant is not told that the room is empty.
        if (description.Length == 0)
            return Results.Problem(
                "The vision model returned no description. Is Ollama running?",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var tags   = AgentOutput.ParseTags(tagsRaw);
        var person = AgentOutput.ContainsPerson(description, tags);
        var label  = AgentOutput.ParseLabel(labelRaw, person, tags);

        // Published before the similarity check: a person entering a familiar room may not
        // change the description enough to be stored, but Home Assistant still needs to know.
        await homeAssistant.PublishAsync(camera, label, description, tags, person);

        var descriptionEmbedding = await embeddingGenerator.GetEmbeddingAsync(description);

        var lastSnapshot = await dbContext.Snapshots
            .Where(s => s.Camera == camera)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync();

        if (lastSnapshot?.DescriptionEmbedding != null)
        {
            var similarity = DescriptionComparer.CosineSimilarity(
                lastSnapshot.DescriptionEmbedding.Value.Memory.Span,
                descriptionEmbedding.Memory.Span);

            if (similarity > 0.95f)
            {
                await File.WriteAllBytesAsync(lastImagePath, imageBytes);
                await homeAssistant.PublishHeartbeatAsync(camera);
                return Results.Ok("No significant change detected (semantic similarity)");
            }
        }

        var sceneSnapshot = new SceneSnapshot
        {
            Camera = camera,
            Label = label,
            Description = description,
            Tags = tags,
            CreatedAt = DateTime.UtcNow,
            DescriptionEmbedding = descriptionEmbedding
        };

        dbContext.Snapshots.Add(sceneSnapshot);
        await dbContext.SaveChangesAsync();

        // Saved only after a full analysis, so that a failed one is retried with the next photo.
        await File.WriteAllBytesAsync(lastImagePath, imageBytes);

        await homeAssistant.PublishHeartbeatAsync(camera);
        return Results.Ok(sceneSnapshot);
    }

    private static async Task<IResult> QueryHandler(
        QueryRequest request,
        SceneSnapshotDbContext db,
        EmbeddingGenerator embeddingGenerator,
        IConfiguration configuration)
    {
        var queryVector = await embeddingGenerator.GetEmbeddingAsync(request.Question);

        var relevant = await db.Snapshots
            .Where(s => s.DescriptionEmbedding != null)
            .OrderBy(s => EF.Functions.VectorDistance("cosine", (SqlVector<float>)s.DescriptionEmbedding!, queryVector))
            .Take(5)
            .Select(s => new { s.Camera, s.Description, s.Tags, s.Label, s.CreatedAt })
            .ToListAsync();

        if (!relevant.Any())
            return Results.Ok("No data in the database.");

        var context = string.Join("\n\n", relevant.Select((s, i) =>
            $"[{i + 1}] {s.CreatedAt:yyyy-MM-dd HH:mm} | camera: {s.Camera} | {s.Label} | {s.Description} | Tags: {string.Join(", ", s.Tags ?? [])}"));

        var prompt = $"""
                      You are an assistant analyzing security camera recordings.
                      Answer the user's question based on the camera records provided below.
                      If there is insufficient data to answer, say so clearly.

                      Camera records:
                      {context}

                      Question: {request.Question}
                      """;

        var ollamaBaseUrl = configuration["Ollama:BaseUrl"] ?? "http://localhost:11434";
        var textModel = configuration["Ollama:TextModel"] ?? "llama3.2";
        var ollama = new OllamaApiClient(new Uri(ollamaBaseUrl)) { SelectedModel = textModel };

        var answer = new StringBuilder();
        await foreach (var chunk in ollama.GenerateAsync(new GenerateRequest { Prompt = prompt }))
            answer.Append(chunk?.Response ?? string.Empty);

        return Results.Ok(new
        {
            Answer = answer.ToString(),
            Sources = relevant.Select(s => new { s.CreatedAt, s.Camera, s.Label })
        });
    }
}

record QueryRequest(string Question);
