using Cafe.Core.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Cafe.Core.Data.Migrations;

[DbContext(typeof(CafeDbContext))]
partial class CafeDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("Cafe.Core.Domain.Order", b =>
            {
                b.Property<long>("Id");
                b.Property<string>("Note").HasDefaultValue("} not a brace");
                b.HasKey("Id");
                b.ToTable("ord_Order");
            });

        modelBuilder.Entity("Cafe.Core.Data.LogRow", b =>
            {
                b.Property<long>("Id");
                b.ToTable("log_Change");
            });

        modelBuilder.Entity("Cafe.Core.Domain.Order", b =>
            {
                b.HasOne("Cafe.Core.Data.LogRow", null).WithMany();
            });

        modelBuilder.Entity("Cafe.Core.Domain.Customer", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT");

                b.Property<string>("Email")
                    .HasMaxLength(200)
                    .HasColumnType("TEXT");

                b.HasKey("Id");

                b.HasIndex("Email")
                    .IsUnique()
                    .HasFilter("Email IS NOT NULL");

                b.ToTable("ord_Customer", (string)null);
            });

        modelBuilder.Entity("Cafe.Core.Domain.Line", b =>
            {
                b.Property<long>("Id")
                    .HasColumnType("INTEGER");

                b.Property<long>("OrderId")
                    .HasColumnType("INTEGER");

                b.Property<long?>("GiftOrderId")
                    .HasColumnType("INTEGER");

                b.Property<long>("CustomerId")
                    .HasColumnType("INTEGER");

                b.Property<long>("DrinkId")
                    .HasColumnType("INTEGER");

                b.Property<long>("ExternalId")
                    .HasColumnType("INTEGER");

                b.Property<int>("Qty")
                    .HasColumnType("INTEGER");

                b.HasKey("Id");

                b.HasIndex("OrderId");

                b.ToTable("ord_Line", null, t =>
                    {
                        t.HasCheckConstraint("CK_ord_Line_Qty", "Qty > 0");
                    });
            });

        modelBuilder.Entity("Cafe.Core.Domain.Line", b =>
            {
                b.HasOne("Cafe.Core.Domain.Order", null)
                    .WithMany()
                    .HasForeignKey("OrderId")
                    .OnDelete(DeleteBehavior.Cascade)
                    .IsRequired();

                b.HasOne("Cafe.Core.Domain.Customer", null)
                    .WithMany()
                    .HasForeignKey("CustomerId")
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired();

                b.HasOne("Cafe.Core.Domain.Order", null)
                    .WithMany()
                    .HasForeignKey("GiftOrderId");
            });
    }
}
