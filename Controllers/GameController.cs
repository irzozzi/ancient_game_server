using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Models.DTOs;
using AncientServer.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AncientServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class GameController : ControllerBase
    {
        private readonly AncientGameContext _context;
        private static readonly Random _rand = new Random();

        private const float CENTER_RADIUS = 0.15f;
        private const float MIN_DISTANCE = 0.1f;

        public GameController(AncientGameContext context)
        {
            _context = context;
        }

        // ========== ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ ==========
        private string? GetPlayerIdFromToken()
        {
            return User.FindFirst("playerId")?.Value;
        }

        private static bool IsTooCloseToCenter(float x, float z, float minDistance)
        {
            float dx = x - 0.5f;
            float dz = z - 0.5f;
            return Math.Sqrt(dx * dx + dz * dz) < minDistance;
        }

        private static bool IsOverlappingWithMines(float x, float z, List<Mine> mines, float minDist)
        {
            foreach (var m in mines)
                if (Math.Abs(m.LocalX - x) < minDist && Math.Abs(m.LocalZ - z) < minDist)
                    return true;
            return false;
        }

        private static bool IsOverlappingWithMobs(float x, float z, List<MobCamp> mobs, float minDist)
        {
            foreach (var m in mobs)
                if (Math.Abs(m.LocalX - x) < minDist && Math.Abs(m.LocalZ - z) < minDist)
                    return true;
            return false;
        }

        private static bool IsOverlappingWithDungeons(float x, float z, List<Dungeon> dungeons, float minDist)
        {
            foreach (var d in dungeons)
                if (Math.Abs(d.LocalX - x) < minDist && Math.Abs(d.LocalZ - z) < minDist)
                    return true;
            return false;
        }

        private static bool IsOverlappingWithSettlements(float x, float z, List<PlayerSettlement> settlements, float minDist)
        {
            foreach (var s in settlements)
                if (Math.Abs(s.LocalX - x) < minDist && Math.Abs(s.LocalZ - z) < minDist)
                    return true;
            return false;
        }

        private static bool IsOverlappingWithAll(float x, float z, City city, float minDist)
        {
            return IsOverlappingWithMines(x, z, city.Mines, minDist) ||
                   IsOverlappingWithMobs(x, z, city.MobCamps, minDist) ||
                   IsOverlappingWithDungeons(x, z, city.Dungeons, minDist) ||
                   IsOverlappingWithSettlements(x, z, city.Settlements, minDist);
        }

        /// <summary>
        /// Заменить выработанную шахту новой. Вызывается после того, как остаток стал нулевым.
        /// Возвращает новую шахту: вызывающий код обязан сообщить её Id в ответе (BASELINE.md, GAME-004).
        /// Внутренний метод, чтобы порядок замены и Id новой шахты можно было проверить тестами
        /// без базы данных.
        /// </summary>
        internal static Mine RespawnMine(City city, Mine oldMine)
        {
            city.Mines.Remove(oldMine);
            float newX, newZ;
            int attempts = 0;
            do
            {
                newX = (float)_rand.NextDouble();
                newZ = (float)_rand.NextDouble();
                attempts++;
                if (attempts > 500) break;
            } while (IsTooCloseToCenter(newX, newZ, CENTER_RADIUS) ||
                     IsOverlappingWithAll(newX, newZ, city, MIN_DISTANCE));

            var newMine = new Mine
            {
                Id = Guid.NewGuid().ToString(),
                Type = oldMine.Type,
                LocalX = newX,
                LocalZ = newZ,
                Amount = oldMine.MaxAmount,
                MaxAmount = oldMine.MaxAmount
            };

            city.Mines.Add(newMine);
            return newMine;
        }

        // ========== СИСТЕМНЫЕ МЕТОДЫ ==========
        [HttpGet("ping")]
        public IActionResult Ping() => Ok(new { message = "pong", serverTime = DateTime.UtcNow });

        [HttpGet("test")]
        public async Task<IActionResult> Test()
        {
            var playersCount = await _context.Players.CountAsync();
            return Ok(new { Message = "Сервер работает", Status = "online", Time = DateTime.UtcNow, PlayersCount = playersCount });
        }

        // ========== КОНТИНЕНТЫ ==========
        [HttpGet("continents")]
        public async Task<IActionResult> GetContinents([FromQuery] string? playerId = null)
        {
            Player? player = null;
            if (!string.IsNullOrEmpty(playerId))
                player = await _context.Players.FindAsync(playerId);

            var continents = await _context.Continents.ToListAsync();

            var result = continents.Select(c => new
            {
                c.Id,
                c.Name,
                c.Element,
                c.Description,
                Players = $"{c.CurrentPlayers}/{c.MaxPlayers}",
                c.LevelRequirement,
                c.CurrentPlayers, c.MaxPlayers,
                CanSpawn = WorldAccess.CanEnter(c, player?.Level ?? 1) && c.CurrentPlayers < c.MaxPlayers,
                IsLocked = !(WorldAccess.CanEnter(c, player?.Level ?? 1))
            });
            return Ok(result);
        }

        // ========== ИГРОКИ ==========
        [Authorize(Policy = "GameAdmin")]
        [HttpGet("players")]
        public async Task<IActionResult> GetPlayers()
        {
            var players = await _context.Players.ToListAsync();
            var continents = await _context.Continents.ToListAsync();

            var list = players.Select(p =>
            {
                var continent = p.ContinentId.HasValue ? continents.FirstOrDefault(c => c.Id == p.ContinentId) : null;
                return new
                {
                    p.Id,
                    p.Username,
                    p.Level,
                    p.Platinum,
                    p.SpiritEnergy,
                    Continent = continent?.Name ?? "Не выбран",
                    SpawnPosition = p.ContinentId.HasValue ? new { p.SpawnX, p.SpawnZ } : null,
                    p.CreatedAt
                };
            });
            return Ok(list);
        }

        [Authorize]
        [HttpGet("player/{id}")]
        public async Task<IActionResult> GetPlayer(string id)
        {
            if (GetPlayerIdFromToken() != id) return NotFound(new { error = "Игрок не найден" });
            var player = await _context.Players.FindAsync(id);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            Continent? continent = null;
            if (player.ContinentId.HasValue)
                continent = await _context.Continents.FindAsync(player.ContinentId.Value);

            return Ok(new
            {
                player.Id,
                player.Username,
                player.Level,
                player.Experience,
                player.Platinum,
                player.SpiritEnergy,
                player.ContinentId,
                Continent = continent?.Name ?? "Не выбран",
                Element = continent?.Element,
                SpawnPosition = player.ContinentId.HasValue ? new { player.SpawnX, player.SpawnZ } : null,
                player.CreatedAt,
                player.LastLogin,
                CityId = player.CityId != -1 ? player.CityId : (int?)null,
                SettlementLocal = player.CityId != -1 ? new { player.SettlementLocalX, player.SettlementLocalZ } : null
            });
        }

        // Старая регистрация — оставляем для совместимости с Unity-клиентом
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
        [HttpPost("register")]
        public async Task<IActionResult> RegisterPlayer([FromBody] RegisterRequest? request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Username) || request.Username.Length < 3 || request.Username.Length > 20)
                return BadRequest(new { error = "Имя должно быть 3-20 символов" });

            var existing = await _context.Players.FirstOrDefaultAsync(p => p.Username.ToLower() == request.Username.ToLower());
            if (existing != null)
                return BadRequest(new { error = "Имя уже занято" });

            var player = new Player
            {
                Username = request.Username.Trim(),
                CreatedAt = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow,
                IsActive = true,
                Level = 1,
                Experience = 0,
                Platinum = 0,
                SpiritEnergy = 0
            };

            _context.Players.Add(player);
            await _context.SaveChangesAsync();

            return Ok(new { success = true, playerId = player.Id, username = player.Username, message = "Зарегистрирован" });
        }

        // ========== СПАВН (ЗАЩИЩЁН JWT) ==========
        [Authorize]
        [HttpPost("spawn")]
        public async Task<IActionResult> SpawnOnContinent([FromBody] SpawnRequest? request)
        {
            if (request == null)
                return BadRequest(new { error = "Неверный запрос" });

            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            // CODEX E: serialize settlement before the one-time estate grant.
            await using var spawnTx = await _context.Database.BeginTransactionAsync();
            await GatheringLock.LockCityAsync(_context, request.CityId);
            await GatheringLock.LockPlayerAsync(_context, playerId);

            var player = await _context.Players.FindAsync(playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });
            if (player.CityId != -1) return BadRequest(new { error = "Игрок уже имеет поселение" });

            await GatheringLock.LockContinentAsync(_context, request.ContinentId);
            var continent = await _context.Continents.FindAsync(request.ContinentId);
            if (continent == null) return NotFound(new { error = "Континент не найден" });
            if (!WorldAccess.CanEnter(continent, player.Level))
                return BadRequest(new { error = $"Требуется уровень {continent.LevelRequirement}" });
            if (continent.CurrentPlayers >= continent.MaxPlayers)
                return BadRequest(new { error = "Континент переполнен" });

            if (request.CityId <= 0) return BadRequest(new { error = "CityId обязателен" });

            var city = await _context.Cities.FindAsync(request.CityId);
            if (city == null) return BadRequest(new { error = "Город не найден" });
            if (city.ContinentId != continent.Id) return BadRequest(new { error = "Город не принадлежит выбранному континенту" });
            if (city.Level != 1) return BadRequest(new { error = "Вы можете заселяться только в город первого уровня (внешний круг)" });
            if (city.Settlements.Count >= City.SettlementCapacity) return BadRequest(new { error = "В этом городе нет свободных мест" });

            float localX, localZ;
            int attempts = 0;
            bool found = false;
            do
            {
                localX = (float)_rand.NextDouble();
                localZ = (float)_rand.NextDouble();
                attempts++;
                if (attempts > 1000) break;
                if (IsTooCloseToCenter(localX, localZ, CENTER_RADIUS)) continue;
                if (IsOverlappingWithAll(localX, localZ, city, 0.04f)) continue;
                found = true;
                break;
            } while (true);

            if (!found) return BadRequest(new { error = "Не удалось найти свободное место в городе" });

            var settlement = new PlayerSettlement
            {
                PlayerId = player.Id,
                LocalX = localX,
                LocalZ = localZ,
                Level = 1
            };
            city.Settlements.Add(settlement);

            float worldX = city.CenterX + (localX - 0.5f) * 20f;
            float worldZ = city.CenterZ + (localZ - 0.5f) * 20f;

            int? oldContinentId = player.ContinentId;
            player.CityId = city.Id;
            player.SettlementLocalX = localX;
            player.SettlementLocalZ = localZ;
            player.ContinentId = continent.Id;
            player.SpawnX = worldX;
            player.SpawnZ = worldZ;
            player.CurrentX = worldX;
            player.CurrentZ = worldZ;
            player.LastLogin = DateTime.UtcNow;

            if (oldContinentId.HasValue && oldContinentId.Value != continent.Id)
            {
                var oldContinent = await _context.Continents.FindAsync(oldContinentId.Value);
                if (oldContinent != null && oldContinent.CurrentPlayers > 0) oldContinent.CurrentPlayers--;
            }
            continent.CurrentPlayers++;

            _context.Entry(city).Property(c => c.Settlements).IsModified = true;

            await _context.SaveChangesAsync();
            await spawnTx.CommitAsync();
            await spawnTx.DisposeAsync();
            // Recoverable separately via POST /api/Estate/provision after a process crash.
            var provision = await EstateProvisioning.ProvisionAsync(_context, playerId,
                "settlement-start-v1", TimeProvider.System);

            return Ok(new
            {
                success = true,
                message = $"Добро пожаловать в город {city.Id} на {continent.Name}!",
                estateProvisioning = provision.Code,
                player = new
                {
                    player.Id,
                    player.Username,
                    player.Level,
                    player.Platinum,
                    player.SpiritEnergy,
                    Continent = continent.Name,
                    CityId = city.Id,
                    CityLevel = city.Level,
                    SettlementLocal = new { localX, localZ },
                    SpawnPosition = new { worldX, worldZ }
                }
            });
        }

        // ========== СБОР РЕСУРСОВ (ЗАЩИЩЁН JWT) ==========
        [Authorize]
        [HttpPost("mines/{mineId}/gather")]
        public async Task<IActionResult> GatherMine(string mineId, [FromBody] GatherMineRequest request)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Unauthorized(new { error = "Токен не содержит playerId" });

            // Количество добычи должно быть задано и положительно. Проверка идёт
            // до любого чтения/сохранения БД, чтобы некорректный запрос не менял
            // ни игрока, ни шахту.
            if (request == null || !request.Amount.HasValue || request.Amount.Value <= 0)
                return BadRequest(new { error = "Количество добычи должно быть положительным" });

            return await Task.FromResult<IActionResult>(StatusCode(410, new
            {
                code = "MARCH_REQUIRED",
                message = "Отправьте отряд к шахте через /api/marches; количество и награду считает сервер."
            }));
        }

        /// <summary>
        /// Один сбор из шахты, защищённый от конкурентных запросов (S13). Шахты хранятся
        /// в JSONB-колонке <c>Cities.Mines</c>, поэтому EF не может обновить одну шахту
        /// частично: читается и записывается весь массив. Чтобы два одновременных запроса
        /// (в том числе из разных процессов сервера) не выдали ресурс дважды и не затёрли
        /// обновление друг друга, порядок такой:
        /// <list type="number">
        /// <item>поиск города и игрока без блокировки — только проверки 404;</item>
        /// <item>открытие транзакции;</item>
        /// <item><c>FOR UPDATE</c> по строке города, затем по строке игрока — блокировка в БД,
        /// а не в памяти процесса;</item>
        /// <item>повторное чтение города и игрока уже под блокировкой, поэтому расчёт идёт
        /// по актуальному остатку шахты;</item>
        /// <item>один <c>SaveChanges</c> на шахту и игрока и явный <c>Commit</c>. Любая ошибка
        /// сохранения откатывает обе стороны, а не только одну.</item>
        /// </list>
        /// При раннем выходе (404/400) транзакция закрывается без Commit и тоже откатывается.
        /// Внутренний метод, чтобы конкурентные сценарии проверялись тестами без HTTP.
        /// </summary>
        internal async Task<IActionResult> GatherMineAtomicAsync(string playerId, string mineId, int requested)
        {
            // Предварительные проверки вне транзакции: они не меняют данные и нужны только
            // для прежних ответов 404. Актуальность перепроверяется ниже, под блокировкой.
            var playerExists = await _context.Players.AsNoTracking().AnyAsync(p => p.Id == playerId);
            if (!playerExists) return NotFound(new { error = "Игрок не найден" });

            var cityId = await GatheringLock.FindCityIdByMineAsync(_context, mineId);
            if (cityId == null) return NotFound(new { error = "Шахта не найдена" });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Блокировки берутся всегда в одном порядке: город → игрок.
            await GatheringLock.LockCityAsync(_context, cityId.Value);
            await GatheringLock.LockPlayerAsync(_context, playerId);

            // Сущности читаются заново после блокировки: если другой процесс успел изменить
            // город, здесь будет его актуальное состояние, а не копия до ожидания.
            var city = await _context.Cities.FirstOrDefaultAsync(c => c.Id == cityId.Value);
            if (city == null) return NotFound(new { error = "Шахта не найдена" });

            var player = await _context.Players.FirstOrDefaultAsync(p => p.Id == playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (player.CityId != city.Id) return BadRequest(new { error = "Вы находитесь не в том городе" });

            // Шахта могла быть заменена новой (респавн) другим запросом — тогда её Id уже нет.
            var mine = city.Mines.FirstOrDefault(m => m.Id == mineId);
            if (mine == null) return NotFound(new { error = "Шахта не найдена" });
            if (mine.Amount <= 0) return BadRequest(new { error = "Шахта истощена" });

            // Арифметика вынесена в чистый расчёт (S11): остаток шахты всегда 0..MaxAmount,
            // выданное количество не больше остатка, бонус континента сохраняется.
            var continent = await _context.Continents.FindAsync(player.ContinentId);
            var outcome = MineGathering.Apply(
                requested,
                mine.Amount,
                mine.MaxAmount,
                mine.Type,
                continent?.BonusType);

            mine.Amount = outcome.RemainingAfter;

            if (mine.Type == "platinum")
                player.Platinum = MineGathering.AddClamped(player.Platinum, outcome.Gathered);
            else
                player.SpiritEnergy = MineGathering.AddClamped(player.SpiritEnergy, outcome.Gathered);

            // Выработанная шахта заменяется новой, её Id и остаток уходят в ответ.
            Mine? respawnedMine = outcome.Respawned ? RespawnMine(city, mine) : null;

            _context.Entry(city).Property(c => c.Mines).IsModified = true;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(BuildGatherResponse(
                outcome,
                mine.Type,
                respawnedMine,
                player.Platinum,
                player.SpiritEnergy));
        }

        /// <summary>
        /// Ответ на сбор ресурсов. Отдельный внутренний метод, чтобы форму ответа (остаток после
        /// операции и Id/остаток новой шахты при респавне) можно было проверить тестами без БД.
        /// Поля прежнего ответа сохранены, новые (<c>respawned</c>, <c>newMineId</c>,
        /// <c>newMineAmount</c>) добавлены и в обычном сборе равны null/false.
        /// </summary>
        internal static object BuildGatherResponse(
            GatherOutcome outcome,
            string resourceType,
            Mine? respawnedMine,
            int platinum,
            int spiritEnergy) =>
            new
            {
                success = true,
                gathered = outcome.Gathered,
                resourceType,
                remaining = outcome.RemainingAfter,
                respawned = outcome.Respawned,
                newMineId = respawnedMine?.Id,
                newMineAmount = respawnedMine?.Amount,
                playerResources = new { platinum, spiritEnergy }
            };

        // ========== ГОРОДА ==========
        [HttpGet("cities")]
        public async Task<IActionResult> GetCities(int continentId, float? minX = null, float? maxX = null, float? minZ = null, float? maxZ = null)
        {
            var query = _context.Cities.Where(c => c.ContinentId == continentId);

            if (minX.HasValue && maxX.HasValue && minZ.HasValue && maxZ.HasValue)
                query = query.Where(c => c.CenterX >= minX && c.CenterX <= maxX && c.CenterZ >= minZ && c.CenterZ <= maxZ);

            var cities = await query.AsNoTracking().Select(c => new
            {
                c.Id, c.Name,
                c.Level,
                c.CenterX,
                c.CenterZ,
                c.Settlements,
                c.CastleOwnerGuildId
            }).ToListAsync();
            return Ok(cities.Select(c => new
            {
                c.Id, c.Name, c.Level, c.CenterX, c.CenterZ, c.CastleOwnerGuildId,
                SettlementsCount = c.Settlements.Count,
                Capacity = City.SettlementCapacity,
                CanSettle = c.Level == 1 && c.Settlements.Count < City.SettlementCapacity
            }));
        }

        [HttpGet("cities/{cityId}")]
        public async Task<IActionResult> GetCity(int cityId)
        {
            // CODEX-REVIEW: респавн меняет тот же JSONB, что и AttackMob.
            // Блокируем город ДО чтения, чтобы не затереть параллельный удар.
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await GatheringLock.LockCityAsync(_context, cityId);
            var city = await _context.Cities.FindAsync(cityId);
            if (city == null) return NotFound("City not found");

            bool changed = false;
            foreach (var mob in city.MobCamps)
            {
                if (!mob.IsAlive && mob.RespawnTime.HasValue && DateTime.UtcNow >= mob.RespawnTime.Value)
                {
                    mob.IsAlive = true;
                    mob.Health = mob.MaxHealth;
                    mob.RespawnTime = null;
                    changed = true;
                }
            }

            if (changed)
            {
                _context.Entry(city).Property(c => c.MobCamps).IsModified = true;
                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();

            return Ok(new
            {
                city.Id,
                city.ContinentId,
                city.Level,
                city.Name,
                Capacity = City.SettlementCapacity,
                city.Buff,
                city.CenterX,
                city.CenterZ,
                city.CastleOwnerGuildId,
                Settlements = city.Settlements.Select(s => new { s.PlayerId, s.LocalX, s.LocalZ, s.Level }),
                Mines = city.Mines.Select(m => new { m.Id, m.Type, m.LocalX, m.LocalZ, m.Amount, m.MaxAmount }),
                MobCamps = city.MobCamps.Select(m => new { m.Id, m.MobType, m.Level, m.LocalX, m.LocalZ, m.IsAlive, m.Health, m.MaxHealth, m.RespawnTime }),
                Dungeons = city.Dungeons.Select(d => new { d.Id, d.DungeonType, d.LocalX, d.LocalZ, d.IsAvailable })
            });
        }

        // ========== СТАТИСТИКА ==========
        [HttpGet("world-stats")]
        public async Task<IActionResult> GetWorldStats()
        {
            await UpdateContinentCounters();

            var totalPlayers = await _context.Players.CountAsync();
            var players = await _context.Players.ToListAsync();
            var continents = await _context.Continents.ToListAsync();

            var playersOnCentral = players.Count(p =>
                p.ContinentId.HasValue &&
                continents.Any(c => c.Id == p.ContinentId.Value && c.IsCentral));

            return Ok(new
            {
                totalPlayers,
                playersOnCentral,
                continents = continents.Select(c => new
                {
                    c.Id,
                    c.Name,
                    c.Element,
                    players = c.CurrentPlayers,
                    maxPlayers = c.MaxPlayers,
                    status = c.CurrentPlayers >= c.MaxPlayers ? "full" : "available"
                })
            });
        }

        [HttpGet("world-map")]
        public async Task<IActionResult> GetWorldMap()
        {
            var continents = await _context.Continents.ToListAsync();

            var result = continents.Select(c => new
            {
                c.Id,
                c.Name,
                c.Element,
                Position = new { c.CenterX, c.CenterZ },
                Radius = c.IsCentral ? 150 : 100,
                Color = c.Element switch
                {
                    "earth" => "#8B4513",
                    "wind" => "#87CEEB",
                    "fire" => "#FF4500",
                    "water" => "#1E90FF",
                    "void" => "#9370DB",
                    _ => "#808080"
                },
                c.IsStarter,
                c.IsCentral,
                PlayerCount = c.CurrentPlayers
            });

            var connections = continents.Where(c => !c.IsCentral).Select(c => new
            {
                From = c.Id,
                To = 5,
                Distance = Math.Sqrt(Math.Pow(c.CenterX, 2) + Math.Pow(c.CenterZ, 2)),
                Type = "elemental_to_central"
            });

            return Ok(new { continents = result, connections, centerContinentId = 5, timestamp = DateTime.UtcNow });
        }

        // ========== ОПЫТ: НАЧИСЛЕНИЕ ТОЛЬКО СЕРВЕРОМ ==========
        /// <summary>
        /// Прямое начисление опыта клиентом закрыто: любой авторизованный игрок мог
        /// передать произвольный Amount и начислить себе опыт (B01).
        /// Опыт начисляется только серверными сценариями: моб, подземелье, промокод.
        /// Ответ остаётся понятным для старого клиента: 403 + success=false, error, message;
        /// поля запроса (PlayerId, Amount) больше не читаются.
        /// </summary>
        [Authorize]
        [HttpPost("gain-experience")]
        public IActionResult GainExperience([FromBody] ExperienceRequest? request)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                error = "Прямое начисление опыта клиентом отключено",
                message = "Опыт начисляется только сервером за игровые действия: победа над мобом, подземелье, промокод."
            });
        }

        [HttpGet("player/{id}/available-continents")]
        public async Task<IActionResult> GetAvailableContinents(string id)
        {
            var player = await _context.Players.FindAsync(id);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            var continents = await _context.Continents.ToListAsync();

            var available = continents
                .Where(c => WorldAccess.CanEnter(c, player.Level))
                .Select(c => new { c.Id, c.Name, c.Element, Players = $"{c.CurrentPlayers}/{c.MaxPlayers}", CanSpawn = true });

            var locked = continents
                .Where(c => !WorldAccess.CanEnter(c, player.Level))
                .Select(c => new { c.Id, c.Name, RequiredLevel = c.LevelRequirement, CurrentLevel = player.Level });

            return Ok(new
            {
                playerId = player.Id,
                playerLevel = player.Level,
                available,
                locked,
                canAccessAtlantis = player.Level >= 10
            });
        }

        // ========== АТАКА МОБА (ЗАЩИЩЁН JWT) ==========
        [Authorize]
        [HttpPost("mobs/{mobId}/attack")]
        public Task<IActionResult> AttackMob(string mobId, [FromBody] AttackMobRequest request)
        {
            var playerId = GetPlayerIdFromToken();
            if (string.IsNullOrEmpty(playerId))
                return Task.FromResult<IActionResult>(Unauthorized(new { error = "Токен не содержит playerId" }));

            return Task.FromResult<IActionResult>(StatusCode(410, new { code = "LEGACY_COMBAT_DISABLED", use = "/api/combat" }));
        }

        /// <summary>
        /// Один удар по мобу, защищённый от конкурентных запросов (S14). Мобы лежат в JSONB-колонке
        /// <c>Cities.MobCamps</c>, поэтому EF записывает весь массив. Без блокировки два одновременных
        /// завершающих удара оба прочитали бы живого моба, оба посчитали его убитым и оба выдали награду,
        /// а второй затёр бы изменение первого. Порядок такой же, как у сбора (S13):
        /// <list type="number">
        /// <item>поиск игрока и города без блокировки — только проверки 404;</item>
        /// <item>открытие транзакции;</item>
        /// <item><c>FOR UPDATE</c> по строке города, затем по строке игрока — блокировка в БД,
        /// а не в памяти процесса, поэтому действует и для других экземпляров сервера;</item>
        /// <item>повторное чтение города, игрока и моба уже под блокировкой: второй удар увидит
        /// <c>IsAlive = false</c> и получит прежний отказ «Моб уже повержен»;</item>
        /// <item>переход живого моба в поверженного и награда игроку сохраняются одним
        /// <c>SaveChanges</c> в этой же транзакции, поэтому ошибка откатывает обе стороны.</item>
        /// </list>
        /// При раннем выходе (404/400) транзакция закрывается без Commit и откатывается.
        /// Боевая математика не менялась: урон <c>Level * 10</c>, здоровье и награды моба — прежние.
        /// Внутренний метод, чтобы конкурентные сценарии проверялись тестами без HTTP.
        /// </summary>
        internal async Task<IActionResult> AttackMobAtomicAsync(string playerId, string mobId)
        {
            // Предварительные проверки вне транзакции: не меняют данные и сохраняют прежние 404.
            // Актуальность перепроверяется ниже, под блокировкой.
            var playerExists = await _context.Players.AsNoTracking().AnyAsync(p => p.Id == playerId);
            if (!playerExists) return NotFound(new { error = "Игрок не найден" });

            var cityId = await MobAttackLock.FindCityIdByMobAsync(_context, mobId);
            if (cityId == null) return NotFound(new { error = "Моб не найден" });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Блокировки берутся всегда в одном порядке: город → игрок (как в сборе S13).
            await GatheringLock.LockCityAsync(_context, cityId.Value);
            await GatheringLock.LockPlayerAsync(_context, playerId);

            // Сущности читаются заново после блокировки: если другой процесс успел изменить
            // город или игрока, здесь будет их актуальное состояние, а не копия до ожидания.
            var city = await _context.Cities.FirstOrDefaultAsync(c => c.Id == cityId.Value);
            if (city == null) return NotFound(new { error = "Моб не найден" });

            var player = await _context.Players.FirstOrDefaultAsync(p => p.Id == playerId);
            if (player == null) return NotFound(new { error = "Игрок не найден" });

            if (player.CityId != city.Id) return BadRequest(new { error = "Вы находитесь не в том городе" });

            var mob = city.MobCamps.FirstOrDefault(m => m.Id == mobId);
            if (mob == null) return NotFound(new { error = "Моб не найден" });
            if (!mob.IsAlive) return BadRequest(new { error = "Моб уже повержен. Ожидайте респавна." });

            int damage = player.Level * 10;
            mob.Health -= damage;

            bool isKilled = mob.Health <= 0;

            if (isKilled)
            {
                int expReward = mob.RewardExp;

                // Награда считается до изменения состояния игрока: при некорректных данных
                // (отрицательный опыт, несогласованный диапазон платины, остаток опыта вне int)
                // исключение возникает раньше первой записи, поэтому частично начисленной
                // награды не остаётся — SaveChanges в этой ветке не вызывается.
                ExperienceGain gain;
                int platinumReward;
                int platinumAfter;
                try
                {
                    gain = ExperienceProgression.GrantExperience(player.Level, player.Experience, expReward);
                    platinumReward = _rand.Next(mob.RewardMinPlatinum, mob.RewardMaxPlatinum + 1);
                    platinumAfter = RewardBalance.Add(player.Platinum, platinumReward);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return BadRequest(new
                    {
                        error = "Награда моба настроена некорректно",
                        message = "Опыт и платина не начислены: данные моба содержат отрицательные или несогласованные значения."
                    });
                }
                catch (OverflowException)
                {
                    return BadRequest(new
                    {
                        error = "Награда моба настроена некорректно",
                        message = "Опыт и платина не начислены: остаток опыта не помещается в допустимый диапазон."
                    });
                }

                // Размер награды и поля ответа прежние; уровень и остаток считает служба.
                player.Level = gain.Level;
                player.Experience = gain.Experience;
                player.Platinum = platinumAfter;

                mob.IsAlive = false;
                mob.Health = 0;
                mob.RespawnTime = DateTime.UtcNow.AddMinutes(1);

                _context.Entry(city).Property(c => c.MobCamps).IsModified = true;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    success = true,
                    message = "Моб побеждён!",
                    damage = damage,
                    isKilled = true,
                    reward = new
                    {
                        exp = expReward,
                        platinum = platinumReward,
                        newLevel = player.Level,
                        levelsGained = gain.LevelsGained
                    },
                    respawnAt = mob.RespawnTime
                });
            }
            else
            {
                _context.Entry(city).Property(c => c.MobCamps).IsModified = true;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    success = true,
                    message = $"Моб получил {damage} урона. Осталось здоровья: {mob.Health}",
                    damage = damage,
                    isKilled = false,
                    remainingHealth = mob.Health
                });
            }
        }

        // ========== ВСПОМОГАТЕЛЬНЫЙ МЕТОД ==========
        private async Task UpdateContinentCounters()
        {
            // A correlated database update avoids lost increments from a stale tracked list.
            await _context.Database.ExecuteSqlRawAsync("""
                UPDATE "Continents" AS c SET "CurrentPlayers" =
                (SELECT COUNT(*)::integer FROM "Players" AS p WHERE p."ContinentId" = c."Id")
                """);
        }
    }
}
