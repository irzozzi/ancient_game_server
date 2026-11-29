using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Data
{
    public class AncientGameContext : DbContext
    {
        public AncientGameContext(DbContextOptions<AncientGameContext> options)
            : base(options)
        {
        }

        public DbSet<Continent> Continents { get; set; }
        public DbSet<City> Cities { get; set; }
        public DbSet<Player> Players { get; set; }
        public DbSet<SupportTicket> SupportTickets { get; set; }
        public DbSet<PromoCode> PromoCodes { get; set; }

        /// <summary>S15: прохождения подземелий по игрокам и суткам (UTC).</summary>
        public DbSet<DungeonCompletion> DungeonCompletions { get; set; }

        /// <summary>H02: экземпляры героев, принадлежащие игрокам (владение и идентичность).</summary>
        public DbSet<PlayerHero> PlayerHeroes { get; set; }

        /// <summary>H04: кошелёк ресурсов развития героев (одна строка на игрока).</summary>
        public DbSet<PlayerHeroLevelResources> PlayerHeroLevelResources { get; set; }

        public DbSet<PlayerHeroFragments> PlayerHeroFragments { get; set; }
        public DbSet<Squad> Squads { get; set; }
        public DbSet<SquadMember> SquadMembers { get; set; }

        /// <summary>E02-02: поместья игроков (основное здание и владелец комнат).</summary>
        public DbSet<Estate> Estates { get; set; }

        /// <summary>E02-02: экземпляры комнат; стабильный SlotId отдельно от Kind.</summary>
        public DbSet<Room> Rooms { get; set; }

        /// <summary>E02-02: единственный общий строительный слот поместья.</summary>
        public DbSet<EstateBuildSlot> EstateBuildSlots { get; set; }

        /// <summary>E02-03: квитанции успешно применённых команд (`owner+scope+commandId`).</summary>
        public DbSet<CommandReceipt> CommandReceipts { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<FaithProgress>(e =>
            {
                e.HasKey(x => x.OwnerId);
                e.Property(x => x.Buffer).HasPrecision(28, 12);
                e.Property(x => x.PerHour).HasPrecision(28, 12);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("FaithProgress", t => t.HasCheckConstraint("CK_FaithProgress_Amounts", "\"Followers\" >= 0 AND \"Buffer\" >= 0 AND \"Buffer\" <= \"BufferCapacity\" AND \"BufferCapacity\" > 0 AND \"PerHour\" >= 0"));
            });
            modelBuilder.Entity<EquipmentItem>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.OwnerId).HasMaxLength(32);
                e.Property(x => x.HeroId).HasMaxLength(32);
                e.Property(x => x.Slot).HasMaxLength(16);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<PlayerHero>().WithMany().HasForeignKey(x => new { x.HeroId, x.OwnerId })
                    .HasPrincipalKey(x => new { x.Id, x.PlayerId }).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => new { x.HeroId, x.Slot }).IsUnique().HasFilter("\"HeroId\" IS NOT NULL");
                e.ToTable("EquipmentItems", t => t.HasCheckConstraint("CK_EquipmentItems_Stats", "\"Level\" BETWEEN 1 AND 35 AND \"Attack\" >= 0 AND \"Health\" >= 0 AND \"Armor\" >= 0"));
            });
            modelBuilder.Entity<CityGarrison>(e =>
            {
                e.HasKey(x => x.CityId);
                e.HasOne<City>().WithMany().HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Squad>().WithMany().HasForeignKey(x => x.SquadId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<BattleReservation>(e =>
            {
                e.HasKey(x => x.HeroId);
                e.HasIndex(x => x.OwnerId);
                e.HasOne<PlayerHero>().WithMany().HasForeignKey(x => x.HeroId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Battle>().WithMany().HasForeignKey(x => x.BattleId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
            });
            // CODEX world: durable journeys, one active operation per shared squad.
            modelBuilder.Entity<March>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.OwnerId).HasMaxLength(32);
                e.Property(x => x.SquadId).HasMaxLength(32);
                e.Property(x => x.CommandId).HasMaxLength(64);
                e.Property(x => x.Kind).HasMaxLength(16);
                e.Property(x => x.TargetId).HasMaxLength(64);
                e.HasIndex(x => new { x.OwnerId, x.CommandId }).IsUnique();
                e.HasIndex(x => x.SquadId).IsUnique().HasFilter("\"Active\"");
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Squad>().WithMany().HasForeignKey(x => x.SquadId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("Marches", t =>
                {
                    t.HasCheckConstraint("CK_Marches_Time", "\"ArrivesAtUtc\" >= \"StartedAtUtc\"");
                    t.HasCheckConstraint("CK_Marches_State", "(\"Active\" AND \"Status\" IN ('outbound','arrived','gathering','battling','returning') AND \"ReturnedAtUtc\" IS NULL) OR (NOT \"Active\" AND \"Status\" = 'returned' AND \"ReturnedAtUtc\" IS NOT NULL)");
                });
            });
            // CODEX E: player row locks serialize every estate command across processes.
            modelBuilder.Entity<EstateOperation>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(32);
                e.Property(x => x.OwnerId).HasMaxLength(32);
                e.Property(x => x.EstateId).HasMaxLength(32);
                e.Property(x => x.TargetId).HasMaxLength(64);
                e.Property(x => x.Kind).HasMaxLength(16);
                e.Property(x => x.Status).HasMaxLength(16);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Estate>().WithMany().HasForeignKey(x => x.EstateId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => x.EstateId).IsUnique().HasFilter("\"Kind\" = 'build' AND \"Status\" <> 'claimed'");
                e.HasIndex(x => new { x.OwnerId, x.Kind, x.TargetId }).IsUnique().HasFilter("\"Status\" <> 'claimed'");
                e.ToTable("EstateOperations", t =>
                {
                    t.HasCheckConstraint("CK_EstateOperations_State", "\"Kind\" IN ('build','shards','heal') AND \"Status\" IN ('running','ready','claimed')");
                    t.HasCheckConstraint("CK_EstateOperations_Time", "\"ReadyAtUtc\" >= \"StartedAtUtc\"");
                });
            });
            modelBuilder.Entity<RoomProduction>(e =>
            {
                e.HasKey(x => x.RoomId);
                e.Property(x => x.Buffer).HasPrecision(28, 12);
                e.Property(x => x.PerHour).HasPrecision(28, 12);
                e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("RoomProductions", t => t.HasCheckConstraint("CK_RoomProductions_Amounts",
                    "\"Buffer\" >= 0 AND \"PerHour\" >= 0 AND \"BufferCapacity\" > 0 AND \"Buffer\" <= \"BufferCapacity\""));
            });
            modelBuilder.Entity<EstateInventory>(e =>
            {
                e.HasKey(x => new { x.OwnerId, x.Item });
                e.Property(x => x.Item).HasMaxLength(64);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("EstateInventories", t => t.HasCheckConstraint("CK_EstateInventories_Amount", "\"Amount\" >= 0"));
            });
            modelBuilder.Entity<Guild>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).HasMaxLength(32); e.Property(x => x.Name).HasMaxLength(40); e.ToTable("Guilds"); });
            modelBuilder.Entity<GuildMembership>(e =>
            {
                e.HasKey(x => x.PlayerId);
                e.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne<Guild>().WithMany().HasForeignKey(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => x.GuildId).IsUnique().HasFilter("\"Role\" = 'leader'");
                e.HasIndex(x => new { x.GuildId, x.Role });
                e.ToTable("GuildMemberships", t => t.HasCheckConstraint("CK_GuildMemberships_Role", "\"Role\" IN ('leader','officer','member')"));
            });
            modelBuilder.Entity<Battle>(e =>
            {
                e.HasKey(b => b.Id);
                e.Property(b => b.Id).HasMaxLength(32);
                e.Property(b => b.PlayerId).HasMaxLength(32);
                e.Property(b => b.SquadId).HasMaxLength(32);
                e.Property(b => b.CommandId).HasMaxLength(64);
                e.Property(b => b.Kind).HasMaxLength(16);
                e.Property(b => b.TargetId).HasMaxLength(64);
                e.Property(b => b.ProfileId).HasMaxLength(64);
                e.Property(b => b.SnapshotJson).HasColumnType("jsonb");
                e.Property(b => b.PlannedResultJson).HasColumnType("jsonb");
                e.Property(b => b.FinalResultJson).HasColumnType("jsonb");
                e.HasIndex(b => new { b.PlayerId, b.CommandId }).IsUnique();
                e.HasIndex(b => b.SquadId).IsUnique().HasFilter("\"Active\"");
                e.HasIndex(b => b.TargetId).IsUnique().HasFilter("\"Active\" AND \"Kind\" = 'camp'");
                e.HasOne<Player>().WithMany().HasForeignKey(b => b.PlayerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("Battles", t => t.HasCheckConstraint("CK_Battles_State",
                    "\"Kind\" IN ('camp','dungeon','city','campaign') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND " +
                    "((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR " +
                    "(NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))"));
            });
            modelBuilder.Entity<HeroCombatHealth>(e =>
            {
                e.HasKey(h => h.HeroId);
                e.HasOne<PlayerHero>().WithOne().HasForeignKey<HeroCombatHealth>(h => h.HeroId).OnDelete(DeleteBehavior.Cascade);
                e.Property(h => h.Health).HasColumnType("numeric");
                e.Property(h => h.MaxHealthAtSave).HasColumnType("numeric");
                e.ToTable("HeroCombatHealth", t => t.HasCheckConstraint("CK_HeroCombatHealth_Range",
                    "\"MaxHealthAtSave\" > 0 AND \"Health\" >= 0 AND \"Health\" <= \"MaxHealthAtSave\""));
            });
            modelBuilder.Entity<CombatTestWallet>(e =>
            {
                e.HasKey(w => w.PlayerId);
                e.HasOne<Player>().WithOne().HasForeignKey<CombatTestWallet>(w => w.PlayerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("CombatTestWallets", t => t.HasCheckConstraint("CK_CombatTestWallets_NonNegative", "\"Tokens\" >= 0"));
            });

            // Континент
            modelBuilder.Entity<Continent>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Element).HasMaxLength(50);
                entity.Property(e => e.BonusType).HasMaxLength(50);
            });

            // Город
            modelBuilder.Entity<City>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).HasMaxLength(100);
                entity.Property(e => e.Buff).HasMaxLength(255);

                // D05: ключ идемпотентного импорта городов. Пустое значение у городов,
                // созданных генератором мира, поэтому индекс частичный: NULL не уникален.
                entity.Property(e => e.ContentId).HasMaxLength(80);
                entity.HasIndex(e => e.ContentId)
                    .IsUnique()
                    .HasFilter("\"ContentId\" IS NOT NULL");

                // Вложенные списки храним как JSONB
                entity.Property(e => e.Settlements)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");

                entity.Property(e => e.Mines)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");

                entity.Property(e => e.MobCamps)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");

                entity.Property(e => e.Dungeons)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");

                entity.HasOne<Continent>()
                    .WithMany()
                    .HasForeignKey(e => e.ContinentId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GameAccount>(e =>
            {
                e.ToTable("GameAccounts");
                e.Property(a => a.Id).HasMaxLength(32);
                e.Property(a => a.Login).HasMaxLength(20);
                e.Property(a => a.LoginKey).HasMaxLength(60);
                e.Property(a => a.PasswordHash).HasMaxLength(100);
                e.HasIndex(a => a.LoginKey).IsUnique();
            });
            modelBuilder.Entity<WebSession>(e =>
            {
                e.ToTable("WebSessions");
                e.HasKey(s => s.TokenHash);
                e.Property(s => s.TokenHash).HasMaxLength(64);
                e.HasIndex(s => s.ExpiresAtUtc);
                e.HasOne<GameAccount>().WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne<Player>().WithMany().HasForeignKey(s => s.PlayerId).OnDelete(DeleteBehavior.SetNull);
            });
            modelBuilder.Entity<CampaignClear>(e =>
            {
                e.ToTable("CampaignClears");
                e.HasKey(c => new { c.PlayerId, c.StageId });
                e.Property(c => c.StageId).HasMaxLength(24);
                e.Property(c => c.BattleId).HasMaxLength(32);
                e.HasOne<Player>().WithMany().HasForeignKey(c => c.PlayerId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<GuildEvent>(e =>
            {
                e.ToTable("GuildEvents");
                e.Property(g => g.Category).HasMaxLength(20);
                e.Property(g => g.Text).HasMaxLength(350);
                e.HasIndex(g => new { g.GuildId, g.OccurredAtUtc });
                e.HasOne<Guild>().WithMany().HasForeignKey(g => g.GuildId).OnDelete(DeleteBehavior.Cascade);
            });

            // Игрок
            modelBuilder.Entity<Player>(entity =>
            {
                // E02-03: златники — целочисленный кошелёк игрока. Ограничение ≥ 0 не даёт
                // увести баланс в минус в обход кода; стартовое значение выдаёт только
                // `estate.provision`, миграция существующим игрокам ничего не начисляет.
                entity.ToTable("Players", table => table.HasCheckConstraint(
                    "CK_Players_DonationCoins_NonNegative",
                    "\"DonationCoins\" >= 0"));

                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.Username).HasMaxLength(20).IsRequired();
                entity.HasIndex(e => e.Username).IsUnique();
                entity.Property(p => p.CreationCommand).HasMaxLength(64);
                entity.HasOne<GameAccount>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(p => new { p.AccountId, p.CreationCommand }).IsUnique();
                entity.Property(e => e.GuildId).HasMaxLength(32);
                entity.Property(e => e.PasswordHash).HasMaxLength(100);
                entity.Property(e => e.AvatarUrl).HasMaxLength(500);
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.Language).HasMaxLength(5);

                // Email
                entity.Property(e => e.Email).HasMaxLength(255);
                entity.HasIndex(e => e.Email).IsUnique().HasFilter("\"Email\" IS NOT NULL");
                entity.Property(e => e.EmailConfirmationToken).HasMaxLength(64);
            });

            // Тикеты поддержки
            modelBuilder.Entity<SupportTicket>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.PlayerId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Subject).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Status).HasMaxLength(20);
                entity.Property(e => e.Category).HasMaxLength(20);

                entity.Property(e => e.Messages)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");

                entity.HasIndex(e => e.PlayerId);
                entity.HasIndex(e => e.Status);
            });

            // Промокоды
            modelBuilder.Entity<PromoCode>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.Code).HasMaxLength(50).IsRequired();
                entity.HasIndex(e => e.Code).IsUnique();
                entity.Property(e => e.Description).HasMaxLength(500);

                entity.Property(e => e.UsedByPlayerIds)
                    .HasColumnType("jsonb")
                    .HasDefaultValueSql("'[]'::jsonb");
            });

            // S15: прохождения подземелий. Персональная суточная отметка:
            // ключ (игрок, подземелье, сутки UTC) запрещает вторую награду за день
            // и на уровне БД, а не только проверкой в контроллере.
            modelBuilder.Entity<DungeonCompletion>(entity =>
            {
                entity.HasKey(e => new { e.PlayerId, e.DungeonId, e.CompletedOn });
                entity.Property(e => e.PlayerId).HasMaxLength(32);
                entity.Property(e => e.DungeonId).HasMaxLength(64);
                entity.Property(e => e.CompletedOn).HasColumnType("date");
                entity.Property(e => e.CompletedAtUtc).HasColumnType("timestamp with time zone");

                entity.HasOne<Player>()
                    .WithMany()
                    .HasForeignKey(e => e.PlayerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // H02: экземпляры героев игрока (ai-memory/HERO-OWNERSHIP.md §4, §5, §9).
            //
            // Шаблон героя здесь не дублируется: имя, класс и редкость живут в контенте
            // `heroes.hero.<slug>`, экземпляр хранит только TemplateId и версию набора
            // (CONTENT-SCHEMA.md §4, §5.2) — это и есть «связь с версией шаблона».
            modelBuilder.Entity<PlayerHero>(entity =>
            {
                entity.ToTable("PlayerHeroes", table =>
                {
                    // Диапазоны из книг проекта дублируются в БД, чтобы их нельзя было обойти
                    // только проверкой в контроллере:
                    // уровень 1…250 — блоки книги характеристик (HERO-OWNERSHIP §6.1, Q2);
                    // звёзды 1…12 — `Инструкция` A1:B13 / `V3:W15` (HERO-OWNERSHIP §6.2);
                    // версия набора ≥ 1 — CONTENT-SCHEMA.md §5.2.
                    table.HasCheckConstraint(
                        "CK_PlayerHeroes_Level",
                        $"\"Level\" >= {PlayerHero.MinLevel} AND \"Level\" <= {PlayerHero.MaxLevel}");
                    table.HasCheckConstraint(
                        "CK_PlayerHeroes_Stars",
                        $"\"Stars\" >= {PlayerHero.MinStars} AND \"Stars\" <= {PlayerHero.MaxStars}");
                    table.HasCheckConstraint(
                        "CK_PlayerHeroes_TemplateVersion",
                        $"\"TemplateVersion\" >= {PlayerHero.MinTemplateVersion}");
                });

                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.PlayerId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.TemplateId).HasMaxLength(PlayerHero.TemplateIdMaxLength).IsRequired();
                entity.Property(e => e.CreatedAtUtc).HasColumnType("timestamp with time zone");

                // Владелец — единственный ключ доступа: выборки всегда фильтруются по PlayerId
                // (O-3, PlayerHeroOwnership), поэтому индекс нужен и списку, и одному герою.
                entity.HasIndex(e => e.PlayerId);

                // Уникальность владения задаётся ниже по решению Q1 от 2026-10-31.

                // O-6: удаление игрока удаляет его героев — как DungeonCompletion, без «сирот».
                entity.HasOne<Player>()
                    .WithMany()
                    .HasForeignKey(e => e.PlayerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // Owner keys ensure membership cannot refer to another player's squad or hero.
            modelBuilder.Entity<PlayerHero>(entity =>
            {
                entity.HasAlternateKey(h => new { h.Id, h.PlayerId });
                entity.HasIndex(h => new { h.PlayerId, h.TemplateId }).IsUnique();
            });
            modelBuilder.Entity<Squad>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.Id).HasMaxLength(32);
                entity.Property(s => s.PlayerId).HasMaxLength(32);
                entity.HasAlternateKey(s => new { s.Id, s.PlayerId });
                entity.HasOne<Player>().WithMany().HasForeignKey(s => s.PlayerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<SquadMember>(entity =>
            {
                entity.ToTable("SquadMembers", t => t.HasCheckConstraint(
                    "CK_SquadMembers_Position", "\"Position\" >= 1 AND \"Position\" <= 5"));
                entity.HasKey(m => new { m.SquadId, m.Position });
                entity.Property(m => m.SquadId).HasMaxLength(32);
                entity.Property(m => m.PlayerId).HasMaxLength(32);
                entity.Property(m => m.PlayerHeroId).HasMaxLength(32);
                entity.HasIndex(m => m.PlayerHeroId).IsUnique();
                entity.HasOne<Squad>().WithMany().HasForeignKey(m => new { m.SquadId, m.PlayerId })
                    .HasPrincipalKey(s => new { s.Id, s.PlayerId }).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<PlayerHero>().WithMany().HasForeignKey(m => new { m.PlayerHeroId, m.PlayerId })
                    .HasPrincipalKey(h => new { h.Id, h.PlayerId }).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PlayerHeroFragments>(entity =>
            {
                entity.ToTable("PlayerHeroFragments", t => t.HasCheckConstraint(
                    "CK_PlayerHeroFragments_Amount", "\"Amount\" >= 0"));
                entity.HasKey(f => f.HeroId);
                entity.Property(f => f.HeroId).HasMaxLength(32);
                entity.HasOne<PlayerHero>().WithOne().HasForeignKey<PlayerHeroFragments>(f => f.HeroId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // H04: кошелёк ресурсов развития героев. Отдельная таблица, чтобы не расширять
            // форму `Players`; ключ — владелец, поэтому у игрока ровно один кошелёк (O-1).
            // Ограничение ≥ 0 дублирует проверку службы в БД (HERO-OWNERSHIP §9 C-3):
            // списание не может увести баланс в минус в обход кода.
            modelBuilder.Entity<PlayerHeroLevelResources>(entity =>
            {
                entity.ToTable("PlayerHeroLevelResources", table => table.HasCheckConstraint(
                    "CK_PlayerHeroLevelResources_NonNegative",
                    "\"ShardsTier1\" >= 0 AND \"ShardsTier2\" >= 0 AND \"ShardsTier3\" >= 0 AND " +
                    "\"ShardsTier4\" >= 0 AND \"ShardsTier5\" >= 0 AND \"ShardsTier6\" >= 0 AND \"Badges\" >= 0"));

                entity.HasKey(e => e.PlayerId);
                entity.Property(e => e.PlayerId).HasMaxLength(32).IsRequired();

                // Удаление игрока удаляет и его кошелёк, как героев (O-6).
                entity.HasOne<Player>()
                    .WithMany()
                    .HasForeignKey(e => e.PlayerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // E02-02: поместье, комнаты и единственный общий строительный слот
            // (SERVER-TIME-AND-COMMANDS.md §8.4, §12.2; E-OWNER-DECISIONS-20261106 B1–B5).
            //
            // Уровень поместья не хранится отдельно: он равен уровню комнаты `kapishche`,
            // иначе появился бы второй источник истины. Уровень комнаты — факт, а не статус
            // операции: `running/ready/claimed` живут в `Operations` (E03/E04, политика U1).
            modelBuilder.Entity<Estate>(entity =>
            {
                entity.ToTable("Estates");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.OwnerId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.CreatedAtUtc).HasColumnType("timestamp with time zone");

                // Индекс нужен чтению «только свои объекты». E02-03 делает его уникальным:
                // у игрока ровно одно стартовое поместье, и повторная выдача невозможна
                // на уровне БД, а не только проверкой обработчика (§12.2).
                entity.HasIndex(e => e.OwnerId)
                    .IsUnique()
                    .HasDatabaseName("UX_Estates_OwnerId");

                // Удаление игрока удаляет поместье, его комнаты и слот — без «сирот»
                // (та же конвенция, что у PlayerHero и DungeonCompletion).
                entity.HasOne<Player>()
                    .WithMany()
                    .HasForeignKey(e => e.OwnerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Room>(entity =>
            {
                entity.ToTable("Rooms", table =>
                {
                    // Уровни всех комнат — 1…35, как в книге `бафы комнат.xlsx` (SB1 `A4:A38`);
                    // BUILDING-DATA-SPEC.md §2: «уровень 1–35 — это уровень Капище (поместья)».
                    table.HasCheckConstraint(
                        "CK_Rooms_Level",
                        $"\"Level\" >= {Room.MinLevel} AND \"Level\" <= {Room.MaxLevel}");

                    // Пустой слот или тип не является комнатой: значение не «исправляется»
                    // базой по умолчанию, а отклоняется.
                    table.HasCheckConstraint(
                        "CK_Rooms_SlotAndKind",
                        "\"SlotId\" <> '' AND \"Kind\" <> ''");
                });

                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.EstateId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.SlotId).HasMaxLength(Room.SlotIdMaxLength).IsRequired();
                entity.Property(e => e.Kind).HasMaxLength(Room.KindMaxLength).IsRequired();
                entity.Property(e => e.CreatedAtUtc).HasColumnType("timestamp with time zone");

                // Стабильный слот уникален в пределах поместья: две комнаты не могут занять
                // один слот. Тип намеренно НЕ уникален (B1–B5, U2): будущие отдельные
                // открываемые комнаты могут иметь одинаковый Kind в разных SlotId.
                entity.HasIndex(e => new { e.EstateId, e.SlotId }).IsUnique();
                entity.HasIndex(e => new { e.EstateId, e.Kind });

                entity.HasOne(e => e.Estate)
                    .WithMany(estate => estate.Rooms)
                    .HasForeignKey(e => e.EstateId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<EstateBuildSlot>(entity =>
            {
                // Ключ — поместье: «один общий строительный слот на поместье» (§8.4)
                // обеспечивается схемой, а не только кодом. Статус стройки не дублируется:
                // его добавит E03 в `Operations` вместе с частичным уникальным индексом (§10.2).
                entity.ToTable("EstateBuildSlots");
                entity.HasKey(e => e.EstateId);
                entity.Property(e => e.EstateId).HasMaxLength(32);
                entity.Property(e => e.CreatedAtUtc).HasColumnType("timestamp with time zone");

                entity.HasOne(e => e.Estate)
                    .WithOne(estate => estate.BuildSlot)
                    .HasForeignKey<EstateBuildSlot>(e => e.EstateId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // E02-03: квитанции команд (SERVER-TIME-AND-COMMANDS.md §3–§4, §7).
            // Уникальный ключ — межпроцессная защита идемпотентности; он не заменяется
            // блокировкой в памяти. Удаление игрока удаляет его квитанции, как поместья.
            modelBuilder.Entity<CommandReceipt>(entity =>
            {
                entity.ToTable("CommandReceipts");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.OwnerId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Scope).HasMaxLength(32).IsRequired();
                entity.Property(e => e.CommandId).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Fingerprint).HasMaxLength(64).IsRequired();
                entity.Property(e => e.OperationId).HasMaxLength(32);
                entity.Property(e => e.ResponseJson).IsRequired();
                entity.Property(e => e.CreatedAtUtc).HasColumnType("timestamp with time zone");

                entity.HasIndex(e => new { e.OwnerId, e.Scope, e.CommandId })
                    .IsUnique()
                    .HasDatabaseName("UX_CommandReceipts_Owner_Scope_Command");
                entity.HasIndex(e => e.OperationId);

                entity.HasOne<Player>()
                    .WithMany()
                    .HasForeignKey(e => e.OwnerId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
