using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Tests;

/// <summary>
/// Разбор ответа контроллера в тестах: HTTP-код и JSON-тело.
/// Принимаются <see cref="ObjectResult"/> и его наследники (Ok/Unauthorized/NotFound),
/// поэтому проверка не зависит от конкретного способа вернуть статус.
/// Тело читается через JsonDocument, чтобы проверки не зависели от экранирования
/// не-ASCII символов сериализатором по умолчанию.
/// </summary>
internal static class TestResponse
{
    public static int StatusCodeOf(IActionResult result) =>
        Assert.IsAssignableFrom<ObjectResult>(result).StatusCode ?? 0;

    public static JsonElement JsonOf(IActionResult result) =>
        JsonDocument.Parse(JsonSerializer.Serialize(Assert.IsAssignableFrom<ObjectResult>(result).Value))
            .RootElement
            .Clone();
}
