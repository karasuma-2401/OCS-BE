using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OCS.Api.Entities;

namespace OCS.Api.Context.Config;

public sealed class ConsignmentContractConfig : IEntityTypeConfiguration<ConsignmentContract>
{
    public void Configure(
        EntityTypeBuilder<ConsignmentContract> builder)
    {
        builder.ToTable("ConsignmentContracts", table =>
        {
            table.HasCheckConstraint("CK_ConsignmentContracts_WithdrawalFeeRate", "\"EarlyWithdrawalFeeRate\" IS NULL OR \"EarlyWithdrawalFeeRate\" BETWEEN 0 AND 100");
            table.HasCheckConstraint(
                "CK_ConsignmentContracts_Dates",
                """
                "EndsAt" > "SignedAt"
                """);

            table.HasCheckConstraint(
                "CK_ConsignmentContracts_Enums",
                """
                "Status" IN ('Active', 'Completed', 'Cancelled')
                AND "ExpiryHandling" IN ('Return', 'Donate')
                """);
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.EarlyWithdrawalFeeRate).HasPrecision(5, 2);

        builder.Property(x => x.Id)
            .ValueGeneratedNever();

        builder.Property(x => x.ContractNumber)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.CustomerNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.CustomerPhoneSnapshot).HasMaxLength(20);
        builder.Property(x => x.CustomerEmailSnapshot).HasMaxLength(254);
        builder.Property(x => x.CustomerIdentitySnapshot).HasMaxLength(20);
        builder.Property(x => x.CustomerAddressSnapshot).HasMaxLength(500);
        builder.Property(x => x.BankCodeSnapshot).HasMaxLength(50);
        builder.Property(x => x.BankAccountNumberSnapshot).HasMaxLength(50);
        builder.Property(x => x.BankAccountHolderSnapshot).HasMaxLength(200);

        builder.Property(x => x.TermsSnapshot).HasMaxLength(OCS.Api.Services.ContractTermsFormatter.MaxPersistedTermsLength);
        builder.Property(x => x.TemplateTitleSnapshot).HasMaxLength(200);
        builder.Property(x => x.OrganizationNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.HeaderTextSnapshot).HasMaxLength(1000);
        builder.Property(x => x.FooterTextSnapshot).HasMaxLength(1000);
        builder.Property(x => x.EmployeeNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.EmployeeTitleSnapshot).HasMaxLength(100);
        builder.Property(x => x.EmployeePhoneSnapshot).HasMaxLength(20);

        builder.HasIndex(x => x.ContractNumber)
            .IsUnique();

        builder.Property(x => x.SignedAt)
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.EndsAt)
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.ExpiryHandling)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(x => x.ActualItemCount)
            .HasDefaultValue(0);

        builder.HasOne(x => x.Customer)
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Appointment)
            .WithMany()
            .HasForeignKey(x => x.AppointmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.CreatedByEmployee)
            .WithMany()
            .HasForeignKey(x => x.CreatedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new
        {
            x.Status,
            x.EndsAt
        });
    }
}
