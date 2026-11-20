using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AncientServer.Controllers
{
    /// <summary>
    /// E02-03: тело `estate.provision`. Полей, кроме `commandId`, нет; неизвестное поле
    /// отклоняется строгим разбором (§3.3), чтобы опечатка не попала в чужое намерение.
    /// </summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class ProvisionEstateRequest
    {
        public string CommandId { get; set; } = string.Empty;
    }

    /// <summary>
    /// E02-03: отдельная однократная команда выдачи стартового поместья.
    ///
    /// Владелец — только claim `playerId` из JWT; параметра `playerId` в маршруте, query
    /// или теле нет. Чужое поместье этой командой не читается и не изменяется: она создаёт
    /// состояние только для текущего владельца.
    ///
    /// CODEX E: вызывается после нового заселения. Этот API также восстанавливает выдачу,
    /// если процесс прервался между сохранением поселения и выдачей поместья.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class EstateController : ControllerBase
    {
        private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web);

        private readonly AncientGameContext _db;
        private readonly TimeProvider _clock;

        public EstateController(AncientGameContext db, TimeProvider? clock = null)
        {
            _db = db;
            _clock = clock ?? TimeProvider.System;
        }

        private string? GetPlayerIdFromToken() => User.FindFirst("playerId")?.Value;

        /// <summary>
        /// Выдать стартовое поместье текущему игроку ровно один раз. Повтор с тем же
        /// `commandId` возвращает сохранённый ответ (`replayed: true`), повтор с другим
        /// `commandId` после выдачи — 409 `ALREADY_CLAIMED`; балансы при этом не меняются.
        /// </summary>
        [HttpPost("provision")]
        public async Task<IActionResult> Provision(
            [FromBody] ProvisionEstateRequest? request,
            CancellationToken ct = default)
        {
            var owner = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(owner))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            if (request is null)
                return BadRequest(new { code = "INVALID_REQUEST" });

            var result = await EstateProvisioning.ProvisionAsync(
                _db, owner, request.CommandId, _clock, ct);

            if (result.Code == "OK")
            {
                if (result.View is null)
                    return StatusCode(500, new { code = "INTERNAL" });

                var body = JsonSerializer.SerializeToNode(result.View, ResponseJsonOptions)!.AsObject();
                body["replayed"] = result.Replayed;
                return Ok(body);
            }

            return result.Code switch
            {
                "INVALID_REQUEST" => BadRequest(new { code = result.Code }),
                "NOT_FOUND" => NotFound(new { code = result.Code }),
                "COMMAND_REUSED" or "ALREADY_CLAIMED" or "SETTLEMENT_REQUIRED" or "BALANCE_LIMIT" => Conflict(new { code = result.Code }),
                _ => StatusCode(500, new { code = "INTERNAL" })
            };
        }
    }
}
