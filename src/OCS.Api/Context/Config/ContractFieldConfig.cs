using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OCS.Api.Entities;

namespace OCS.Api.Context.Config;

public sealed class ContractFieldConfig : IEntityTypeConfiguration<ContractField>
{
    public void Configure(EntityTypeBuilder<ContractField> builder)
    {
        builder.ToTable("ContractFields");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Key).HasMaxLength(60).IsRequired();
        builder.HasIndex(x => x.Key).IsUnique();
        builder.Property(x => x.Label).HasMaxLength(60).IsRequired();
        builder.HasIndex(x => x.Label).IsUnique();
        builder.Property(x => x.Value).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
    }
}
