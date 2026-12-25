using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OCS.Api.Entities;

namespace OCS.Api.Context.Config;

public sealed class ContractSampleValueConfig : IEntityTypeConfiguration<ContractSampleValue>
{
    public void Configure(EntityTypeBuilder<ContractSampleValue> builder)
    {
        builder.ToTable("ContractSampleValues");
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(60);
        builder.Property(x => x.Value).HasMaxLength(500).IsRequired();
    }
}
