using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Chatbot.Infrastructure.Persistence.Configurations;
public sealed class PropuestaCvChatConfiguration : IEntityTypeConfiguration<PropuestaCvChat>
{
    public void Configure(EntityTypeBuilder<PropuestaCvChat> b)
    {
        b.ToTable("propuestas_cv_chat");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.ChatId);
        b.Property(x => x.Titulo).HasMaxLength(200);
        b.Property(x => x.Estado).HasMaxLength(20);
        b.Property(x => x.TextoOriginal).HasMaxLength(50000);
        b.Property(x => x.TextoPropuesto).HasMaxLength(50000);
        b.HasOne<Chat>().WithMany().HasForeignKey(x => x.ChatId).OnDelete(DeleteBehavior.Cascade);
    }
}
