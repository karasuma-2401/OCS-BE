using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OCS.Api.Entities;
using OCS.Api.Services;

namespace OCS.Api.Context.Config;

public sealed class ContractTemplateConfig : IEntityTypeConfiguration<ContractTemplate>
{
    public void Configure(EntityTypeBuilder<ContractTemplate> builder)
    {
        builder.ToTable("ContractTemplates");
        builder.HasKey(x => x.Id);
        // Mẫu số 1 có từ trước, nên mã mới bắt đầu từ 2.
        builder.Property(x => x.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 2);
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired().HasDefaultValue("Mẫu hợp đồng ký gửi");
        builder.Property(x => x.IsActive).HasDefaultValue(false);
        builder.HasIndex(x => x.IsActive).IsUnique().HasFilter("\"IsActive\"");
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.OrganizationName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.HeaderText).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.FooterText).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.DefaultTerms).HasMaxLength(ContractTermsFormatter.MaxPersistedTermsLength).IsRequired();
        builder.Property(x => x.FieldMappingsJson).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
    }
}
