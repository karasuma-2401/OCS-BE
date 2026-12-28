-- Run immediately after --seed-full, before recording new transactions or rendering contract PDFs.
-- Each row should have actual = expected.
WITH checks(label, actual, expected) AS (
    VALUES
      ('accounts', (SELECT count(*) FROM "Accounts"), 13),
      ('login accounts', (SELECT count(*) FROM "Accounts" WHERE "PasswordHash" IS NOT NULL AND "EmailVerifiedAt" IS NOT NULL), 4),
      ('time slots', (SELECT count(*) FROM "AppointmentTimeSlots" WHERE "IsActive"), 6),
      ('appointments', (SELECT count(*) FROM "Appointments"), 14),
      ('brands', (SELECT count(*) FROM "Brands" WHERE "IsActive"), 21),
      ('contracts', (SELECT count(*) FROM "ConsignmentContracts"), 9),
      ('contract snapshots', (SELECT count(*) FROM "ContractDocuments" d
           JOIN "ConsignmentContracts" c ON c."Id" = d."ContractId"
           WHERE jsonb_array_length(convert_from(d."Content", 'UTF8')::jsonb->'products') = c."ActualItemCount"
             AND c."ActualItemCount" = (SELECT count(*) FROM "Products" p WHERE p."ConsignmentContractId" = c."Id")), 9),
      ('stock barcodes', (SELECT count(DISTINCT "Barcode") FROM "Products"), 60),
      ('V2 products visible with matching R2 covers & 2 detail crops', (SELECT count(DISTINCT p."Id") FROM "Products" p
           JOIN "Categories" c ON c."Id" = p."CategoryId" AND c."IsActive"
           JOIN "Brands" b ON b."Id" = p."BrandId" AND b."IsActive"
           JOIN "ProductImages" i ON i."ProductId" = p."Id" AND i."ImageType" = 'Cover'
           WHERE p."Status" = 'OnSale' AND NOT p."IsReservedForWithdrawal"
             AND p."Barcode" LIKE 'V2-%'
             AND i."Url" ~ ('^/api/storage/products/seed/BC-' || right(p."Barcode",4) || '-[a-f0-9]{64}[.]jpg$')
             AND (SELECT count(*) FROM "ProductImages" d WHERE d."ProductId" = p."Id" AND d."ImageType" = 'Detail') = 2), 32),
      ('unique seed image URLs (32 covers + 64 details)', (SELECT count(DISTINCT "Url") FROM "ProductImages"), 96),
      ('sold products', (SELECT count(*) FROM "Products" WHERE "Status" = 'Sold'), 18),
      ('inspections', (SELECT count(*) FROM "BuyoutInspections"), 12),
      ('paid buyouts', (SELECT count(*) FROM "Buyouts" WHERE "PaidAt" IS NOT NULL), 10),
      ('paid invoices matching lines and payments', (SELECT count(*) FROM "SaleInvoices" i
           WHERE i."PaymentStatus" = 'Paid' AND i."TotalAmount" =
               (SELECT sum(l."SalePrice") FROM "SaleInvoiceLines" l WHERE l."SaleInvoiceId" = i."Id")
             AND i."TotalAmount" = (SELECT sum(t."Amount") FROM "FinancialTransactions" t
               WHERE t."SaleInvoiceId" = i."Id" AND t."Type" = 'Income' AND t."Status" = 'Success')), 11),
      ('income VND', (SELECT sum("Amount") FROM "FinancialTransactions" WHERE "Type" = 'Income'), 4208500),
      ('expenses VND', (SELECT sum("Amount") FROM "FinancialTransactions" WHERE "Type" = 'Expense'), 2538500),
      ('pending payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Pending'), 285000),
      ('approved payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Approved'), 427500),
      ('transferred payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Transferred'), 386250),
      ('completed payout VND', (SELECT sum("TotalAmount") FROM "Payouts" WHERE "Status" = 'Completed'), 777250),
      ('expiry cases', (SELECT count(*) FROM "ExpiryProcessings"), 3),
      ('donation receipts', (SELECT count(*) FROM "DonationReceipts"), 1),
      ('incident reports', (SELECT count(*) FROM "IncidentReports"), 3),
      ('early withdrawals', (SELECT count(*) FROM "EarlyWithdrawals"), 3),
      ('notifications', (SELECT count(*) FROM "Notifications"), 12)
)
SELECT label, actual, expected, actual IS NOT DISTINCT FROM expected AS ok FROM checks;
