using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OCS.Api.Entities;

namespace OCS.Api.Context.Config;

public sealed class BuyoutConfig : IEntityTypeConfiguration<Buyout>
{
    public void Configure(EntityTypeBuilder<Buyout> builder)
    {
        builder.ToTable("Buyouts", table =>
        {
            table.HasCheckConstraint(
                "CK_Buyouts_Total",
                """
                "TotalPurchasePrice" >= 0
                """);

            table.HasCheckConstraint(
                "CK_Buyouts_Status",
                """
                "Status" IN ('Pending', 'Approved', 'Rejected')
                """);

            table.HasCheckConstraint(
                "CK_Buyouts_Approver",
                """
                "Status" <> 'Approved'
                OR "ApprovedByEmployeeId" IS NOT NULL OR "IsAutoApproved" = TRUE
                """);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .ValueGeneratedNever();

        builder.Property(x => x.BuyoutNumber)
            .HasMaxLength(50)
            .IsRequired();

        builder.HasIndex(x => x.BuyoutNumber)
            .IsUnique();

        builder.Property(x => x.TotalPurchasePrice)
            .HasPrecision(18, 2);

        builder.Property(x => x.SignatureContentType).HasMaxLength(20);
        builder.Property(x => x.EmployeeSignatureContentType).HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.Property(x => x.RejectionReason).HasMaxLength(1000);
        builder.Property(x => x.ApprovalDecisionReason).HasMaxLength(50);
        builder.Property(x => x.AppliedApprovalThreshold).HasPrecision(18, 2);
        builder.HasOne<EmployeeProfile>().WithMany().HasForeignKey(x => x.PaidByEmployeeId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.HasOne(x => x.Customer)
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.CreatedByEmployee)
            .WithMany()
            .HasForeignKey(x => x.CreatedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.ApprovedByEmployee)
            .WithMany()
            .HasForeignKey(x => x.ApprovedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
