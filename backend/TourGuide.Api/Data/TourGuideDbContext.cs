using Microsoft.EntityFrameworkCore;

namespace TourGuide.Api.Data;

public class TourGuideDbContext(DbContextOptions<TourGuideDbContext> options) : DbContext(options)
{
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Story> Stories => Set<Story>();
    public DbSet<StoryAudio> StoryAudios => Set<StoryAudio>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Place>(place =>
        {
            place.HasKey(p => p.PageId);
            place.Property(p => p.PageId).ValueGeneratedNever();
            place.Property(p => p.Title).HasMaxLength(Place.TitleMaxLength);
            place.Property(p => p.Language).HasMaxLength(Story.LanguageMaxLength);
        });

        modelBuilder.Entity<Story>(story =>
        {
            story.Property(s => s.Language).HasMaxLength(Story.LanguageMaxLength);
            story.Property(s => s.Model).HasMaxLength(Story.ModelMaxLength);
            story.HasOne(s => s.Place)
                .WithMany(p => p.Stories)
                .HasForeignKey(s => s.PageId)
                .OnDelete(DeleteBehavior.Cascade);
            // One story per place and language: the database refuses a duplicate.
            story.HasIndex(s => new { s.PageId, s.Language }).IsUnique();
        });

        modelBuilder.Entity<StoryAudio>(audio =>
        {
            audio.Property(a => a.Voice).HasMaxLength(StoryAudio.VoiceMaxLength);
            audio.Property(a => a.Model).HasMaxLength(StoryAudio.ModelMaxLength);
            audio.Property(a => a.ContentType).HasMaxLength(StoryAudio.ContentTypeMaxLength);
            audio.HasOne(a => a.Story)
                .WithMany()
                .HasForeignKey(a => a.StoryId)
                .OnDelete(DeleteBehavior.Cascade);
            // One recording per story and voice: a parallel request's duplicate is refused.
            audio.HasIndex(a => new { a.StoryId, a.Voice }).IsUnique();
        });
    }
}
