using HmmReborn.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Match> Matches => Set<Match>();
    public DbSet<MatchPlayer> MatchPlayers => Set<MatchPlayer>();
    public DbSet<Challenge> Challenges => Set<Challenge>();
    public DbSet<OwnedItem> OwnedItems => Set<OwnedItem>();
    public DbSet<EquippedItem> EquippedItems => Set<EquippedItem>();
    public DbSet<PassProgress> PassProgress => Set<PassProgress>();
    public DbSet<UserMission> UserMissions => Set<UserMission>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<FriendInvite> FriendInvites => Set<FriendInvite>();
    public DbSet<PlayerReport> PlayerReports => Set<PlayerReport>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(16).IsRequired();
            e.Property(x => x.UsernameNormalized).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.UsernameNormalized).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(200).IsRequired();
            e.Property(x => x.Role).HasMaxLength(16);
            e.Property(x => x.FavoriteCar).HasMaxLength(32);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.SessionId).HasMaxLength(32);
            e.HasIndex(x => x.Wins);
        });

        b.Entity<Match>(e =>
        {
            e.Property(x => x.RoomCode).HasMaxLength(8);
            e.Property(x => x.WinnerTeam).HasMaxLength(8);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasMany(x => x.Players).WithOne(p => p.Match!).HasForeignKey(p => p.MatchId);
        });

        b.Entity<MatchPlayer>(e =>
        {
            e.Property(x => x.Team).HasMaxLength(8);
            e.Property(x => x.Car).HasMaxLength(32);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => x.UserId);
        });

        b.Entity<PassProgress>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.Property(x => x.FreeClaimed).HasMaxLength(1000);
            e.Property(x => x.PremiumClaimed).HasMaxLength(1000);
        });
        b.Entity<UserMission>(e =>
        {
            e.Property(x => x.Values).HasMaxLength(200);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.Season, x.Index }).IsUnique();
        });
        b.Entity<EquippedItem>(e =>
        {
            e.Property(x => x.ItemId).HasMaxLength(36).IsRequired();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.Slot }).IsUnique();
        });
        b.Entity<OwnedItem>(e =>
        {
            e.Property(x => x.ItemId).HasMaxLength(48).IsRequired(); // "g:" + guid
            e.Property(x => x.PaidCurrency).HasMaxLength(8);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.ItemId }).IsUnique(); // can't own the same skin twice
        });

        b.Entity<Friendship>(e =>
        {
            e.HasOne(x => x.Friend).WithMany().HasForeignKey(x => x.FriendId);
            e.HasIndex(x => new { x.UserId, x.FriendId }).IsUnique();
        });
        b.Entity<PlayerReport>(e =>
        {
            e.HasOne(x => x.Reporter).WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Target).WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Text).HasMaxLength(500);
            e.HasIndex(x => x.TargetId);
            e.HasIndex(x => new { x.ReporterId, x.TargetId, x.MatchId });
        });

        b.Entity<FriendInvite>(e =>
        {
            e.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.FromUserId, x.ToUserId }).IsUnique();
            e.HasIndex(x => x.ToUserId);
        });

        b.Entity<Challenge>(e =>
        {
            e.Property(x => x.Message).HasMaxLength(140);
            e.Property(x => x.RoomCode).HasMaxLength(8);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ToUserId, x.Status });
            e.HasIndex(x => new { x.FromUserId, x.Status });
        });
    }
}
