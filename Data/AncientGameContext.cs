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

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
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
                e.HasIndex(b => b.PlayerId).IsUnique().HasFilter("\"Active\"");
                e.HasIndex(b => b.TargetId).IsUnique().HasFilter("\"Active\" AND \"Kind\" = 'camp'");
                e.HasOne<Player>().WithMany().HasForeignKey(b => b.PlayerId).OnDelete(DeleteBehavior.Cascade);
                e.ToTable("Battles", t => t.HasCheckConstraint("CK_Battles_State",
                    "\"Kind\" IN ('camp','dungeon') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND " +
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

            // Игрок
            modelBuilder.Entity<Player>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(32);
                entity.Property(e => e.Username).HasMaxLength(20).IsRequired();
                entity.HasIndex(e => e.Username).IsUnique();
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
        }
    }
}