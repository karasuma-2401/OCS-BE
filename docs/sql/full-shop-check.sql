-- Run immediately after --seed-full, before recording new transactions or rendering contract PDFs.
-- Each row should have actual = expected.
WITH checks(label, actual, expected) AS (
    VALUES
      ('accounts', (SELECT count(*) FROM "Accounts"), 13),
      ('login accounts', (SELECT count(*) FROM "Accounts" WHERE "PasswordHash" IS NOT NULL AND "EmailVerifiedAt" IS NOT NULL), 4),
      ('time slots', (SELECT count(*) FROM "AppointmentTimeSlots" WHERE "IsActive"), 6),
      ('appointments with tracking numbers', (SELECT count(*) FROM "Appointments" WHERE "TrackingNumber" ~ '^APT-[0-9]{6}-[0-9]{4}$'), 14),
      ('brands', (SELECT count(*) FROM "Brands" WHERE "IsActive"), 21),
      ('contracts with HD numbers', (SELECT count(*) FROM "ConsignmentContracts" WHERE "ContractNumber" ~ '^HD-[0-9]{8}-[0-9]{3}$'), 9),
      ('contract snapshots', (SELECT count(*) FROM "ContractDocuments" d
           JOIN "ConsignmentContracts" c ON c."Id" = d."ContractId"
           WHERE jsonb_array_length(convert_from(d."Content", 'UTF8')::jsonb->'products') = c."ActualItemCount"
             AND c."ActualItemCount" = (SELECT count(*) FROM "Products" p WHERE p."ConsignmentContractId" = c."Id")), 9),
      ('stock barcodes matching source prefix', (SELECT count(DISTINCT "Barcode") FROM "Products"
           WHERE ("SourceType" = 'Consignment' AND "Barcode" ~ '^OCS-[0-9]{6}-[0-9]{4}$')
              OR ("SourceType" = 'Buyout' AND "Barcode" ~ '^BO-[0-9]{6}-[0-9]{4}$')
              OR ("SourceType" = 'StoreOwned' AND "Barcode" ~ '^SO-[0-9]{6}-[0-9]{4}$')), 60),
      ('storefront products visible with matching R2 covers & 2 detail crops', (SELECT count(DISTINCT p."Id") FROM "Products" p
           JOIN "Categories" c ON c."Id" = p."CategoryId" AND c."IsActive"
           JOIN "Brands" b ON b."Id" = p."BrandId" AND b."IsActive"
           JOIN "ProductImages" i ON i."ProductId" = p."Id" AND i."ImageType" = 'Cover'
           WHERE p."Status" = 'OnSale' AND NOT p."IsReservedForWithdrawal"
             AND i."Url" ~ '^/api/storage/products/seed/BC-[0-9]{4}-[a-f0-9]{64}[.]jpg$'
             AND (SELECT count(*) FROM "ProductImages" d WHERE d."ProductId" = p."Id" AND d."ImageType" = 'Detail') = 2), 32),
      ('unique seed image URLs (32 covers + 64 details)', (SELECT count(DISTINCT "Url") FROM "ProductImages"), 96),
      ('sold products', (SELECT count(*) FROM "Products" WHERE "Status" = 'Sold'), 18),
      ('inspections', (SELECT count(*) FROM "BuyoutInspections"), 12),
      ('paid buyouts with BO numbers', (SELECT count(*) FROM "Buyouts" WHERE "PaidAt" IS NOT NULL AND "BuyoutNumber" ~ '^BO-[0-9]{8}-[0-9]{4}$'), 10),
      ('paid invoices matching lines and payments', (SELECT count(*) FROM "SaleInvoices" i
           WHERE i."PaymentStatus" = 'Paid' AND i."InvoiceNumber" ~ '^INV[0-9]{17}$' AND i."TotalAmount" =
               (SELECT sum(l."SalePrice") FROM "SaleInvoiceLines" l WHERE l."SaleInvoiceId" = i."Id")
             AND i."TotalAmount" = (SELECT sum(t."Amount") FROM "FinancialTransactions" t
               WHERE t."SaleInvoiceId" = i."Id" AND t."Type" = 'Income' AND t."Status" = 'Success')), 11),
      ('income VND', (SELECT sum("Amount") FROM "FinancialTransactions" WHERE "Type" = 'Income'), 4208500),
      ('expenses VND', (SELECT sum("Amount") FROM "FinancialTransactions" WHERE "Type" = 'Expense'), 2538500),
      ('pending payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Pending' AND "PayoutNumber" ~ '^PO-[0-9]{14}-[a-f0-9]{10}$'), 285000),
      ('approved payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Approved' AND "PayoutNumber" ~ '^PO-[0-9]{14}-[a-f0-9]{10}$'), 427500),
      ('transferred payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Transferred' AND "PayoutNumber" ~ '^PO-[0-9]{14}-[a-f0-9]{10}$'), 386250),
      ('completed payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Completed' AND "PayoutNumber" ~ '^PO-[0-9]{14}-[a-f0-9]{10}$'), 777250),
      ('expiry cases', (SELECT count(*) FROM "ExpiryProcessings"), 3),
      ('donation receipts', (SELECT count(*) FROM "DonationReceipts" WHERE "ReceiptNumber" ~ '^QG-[a-f0-9]{32}$'), 1),
      ('incident reports', (SELECT count(*) FROM "IncidentReports"), 3),
      ('early withdrawals', (SELECT count(*) FROM "EarlyWithdrawals"), 3),
      ('notifications', (SELECT count(*) FROM "Notifications"), 12),
      ('admin account & expiry permissions', (SELECT count(*) FROM "RolePermissions" rp
           JOIN "Roles" r ON r."Id" = rp."RoleId" AND r."Code" = 'Admin'
           JOIN "Permissions" p ON p."Id" = rp."PermissionId"
           WHERE p."Code" IN ('accounts.create', 'accounts.update', 'accounts.status',
                              'accounts.history', 'accounts.reset-password',
                              'expiry.read', 'expiry.mark-unclaimed')), 7),
      ('goods in shop for stock count', (SELECT count(*) FROM "Products"
           WHERE "Status" IN ('PendingProcessing', 'OnSale', 'Expired', 'IncidentPending')), 38),
      ('stock count permission for Admin, Manager & Staff', (SELECT count(*) FROM "RolePermissions" rp
           JOIN "Roles" r ON r."Id" = rp."RoleId" AND r."Code" IN ('Admin', 'Manager', 'Staff')
           JOIN "Permissions" p ON p."Id" = rp."PermissionId"
           WHERE p."Code" = 'products.stock-count'), 3)
)
SELECT label, actual, expected, actual IS NOT DISTINCT FROM expected AS ok FROM checks;
