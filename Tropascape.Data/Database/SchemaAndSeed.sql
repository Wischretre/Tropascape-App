/* ============================================================================
   Tropascape Café ERP - Desktop (Windows Forms) local schema and seed
   Target: Microsoft SQL Server (.\SQLEXPRESS or (localdb)\MSSQLLocalDB)
   Database: TropascapeDb
   Purpose: the COMPLETE schema and default seed for the Windows Forms app.
            Creates every table, constraint, column, index and sequence the app uses,
            then seeds roles, permissions, units of measure, the CEO role links and the
            default 'admin' account. Business rules live in the C# repositories and
            services, not in this script.
   Idempotent: safe to run more than once on an existing database.
   Default account: login 'admin'. Its password hash is set by DatabaseBootstrapper (C#).
   ============================================================================ */

/* ---------------------------------------------------------------------------
   001 - profiles (employee accounts). Local login fields added:
         email (unique login name) and password_hash (PBKDF2 string).
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.profiles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.profiles (
        id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_profiles_id DEFAULT NEWID(),
        full_name        NVARCHAR(200)    NOT NULL,
        email            NVARCHAR(256)    NOT NULL,
        password_hash    NVARCHAR(400)    NULL,
        account_status   NVARCHAR(50)     NOT NULL CONSTRAINT DF_profiles_account_status DEFAULT N'active',
        created_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_profiles_created_at DEFAULT SYSDATETIMEOFFSET(),
        deactivated_at   DATETIMEOFFSET   NULL,
        CONSTRAINT PK_profiles PRIMARY KEY (id),
        CONSTRAINT UQ_profiles_email UNIQUE (email)
    );
END
GO

/* ---------------------------------------------------------------------------
   001 - roles
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.roles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.roles (
        id          UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_roles_id DEFAULT NEWID(),
        role_code   NVARCHAR(100)    NOT NULL,
        role_name   NVARCHAR(200)    NOT NULL,
        active      BIT              NOT NULL CONSTRAINT DF_roles_active DEFAULT 1,
        CONSTRAINT PK_roles PRIMARY KEY (id),
        CONSTRAINT UQ_roles_role_code UNIQUE (role_code)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - permissions
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.permissions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.permissions (
        id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_permissions_id DEFAULT NEWID(),
        permission_code  NVARCHAR(100)    NOT NULL,
        description      NVARCHAR(500)    NULL,
        CONSTRAINT PK_permissions PRIMARY KEY (id),
        CONSTRAINT UQ_permissions_code UNIQUE (permission_code)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - user_roles
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.user_roles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.user_roles (
        user_id      UNIQUEIDENTIFIER NOT NULL,
        role_id      UNIQUEIDENTIFIER NOT NULL,
        assigned_by  UNIQUEIDENTIFIER NULL,
        assigned_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_user_roles_assigned_at DEFAULT SYSDATETIMEOFFSET(),
        revoked_at   DATETIMEOFFSET   NULL,
        CONSTRAINT PK_user_roles PRIMARY KEY (user_id, role_id),
        CONSTRAINT FK_user_roles_user FOREIGN KEY (user_id) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_user_roles_role FOREIGN KEY (role_id) REFERENCES dbo.roles (id),
        CONSTRAINT FK_user_roles_assigned_by FOREIGN KEY (assigned_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - role_permissions
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.role_permissions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.role_permissions (
        role_id        UNIQUEIDENTIFIER NOT NULL,
        permission_id  UNIQUEIDENTIFIER NOT NULL,
        CONSTRAINT PK_role_permissions PRIMARY KEY (role_id, permission_id),
        CONSTRAINT FK_role_permissions_role FOREIGN KEY (role_id) REFERENCES dbo.roles (id),
        CONSTRAINT FK_role_permissions_permission FOREIGN KEY (permission_id) REFERENCES dbo.permissions (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - activity_logs (business event history, append-only)
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.activity_logs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.activity_logs (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_activity_logs_id DEFAULT NEWID(),
        actor_id     UNIQUEIDENTIFIER NULL,
        action       NVARCHAR(100)    NOT NULL,
        entity_type  NVARCHAR(100)    NOT NULL,
        entity_id    UNIQUEIDENTIFIER NULL,
        occurred_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_activity_logs_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        metadata     NVARCHAR(MAX)    NULL,
        CONSTRAINT PK_activity_logs PRIMARY KEY (id),
        CONSTRAINT CK_activity_logs_metadata CHECK (metadata IS NULL OR ISJSON(metadata) = 1),
        CONSTRAINT FK_activity_logs_actor FOREIGN KEY (actor_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - security_logs (failed authorization and security events, no secrets)
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.security_logs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.security_logs (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_security_logs_id DEFAULT NEWID(),
        actor_id     UNIQUEIDENTIFIER NULL,
        event_type   NVARCHAR(100)    NOT NULL,
        occurred_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_security_logs_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        context      NVARCHAR(MAX)    NULL,
        CONSTRAINT PK_security_logs PRIMARY KEY (id),
        CONSTRAINT CK_security_logs_context CHECK (context IS NULL OR ISJSON(context) = 1),
        CONSTRAINT FK_security_logs_actor FOREIGN KEY (actor_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - notifications
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.notifications', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.notifications (
        id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_notifications_id DEFAULT NEWID(),
        recipient_id      UNIQUEIDENTIFIER NOT NULL,
        notification_type NVARCHAR(100)    NOT NULL,
        source_type       NVARCHAR(100)    NULL,
        source_id         UNIQUEIDENTIFIER NULL,
        created_at        DATETIMEOFFSET   NOT NULL CONSTRAINT DF_notifications_created_at DEFAULT SYSDATETIMEOFFSET(),
        read_at           DATETIMEOFFSET   NULL,
        status            NVARCHAR(50)     NOT NULL CONSTRAINT DF_notifications_status DEFAULT N'unread',
        CONSTRAINT PK_notifications PRIMARY KEY (id),
        CONSTRAINT FK_notifications_recipient FOREIGN KEY (recipient_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - notification_events (read receipts and reminder attempts)
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.notification_events', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.notification_events (
        id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_notification_events_id DEFAULT NEWID(),
        notification_id  UNIQUEIDENTIFIER NOT NULL,
        event_type       NVARCHAR(100)    NOT NULL,
        occurred_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_notification_events_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        metadata         NVARCHAR(MAX)    NULL,
        CONSTRAINT PK_notification_events PRIMARY KEY (id),
        CONSTRAINT CK_notification_events_metadata CHECK (metadata IS NULL OR ISJSON(metadata) = 1),
        CONSTRAINT FK_notification_events_notification FOREIGN KEY (notification_id) REFERENCES dbo.notifications (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - attachments (metadata only; file bytes live in a file store, not SQL)
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.attachments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.attachments (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_attachments_id DEFAULT NEWID(),
        storage_key  NVARCHAR(500)    NOT NULL,
        file_name    NVARCHAR(260)    NOT NULL,
        mime_type    NVARCHAR(200)    NULL,
        size_bytes   BIGINT           NULL,
        uploaded_by  UNIQUEIDENTIFIER NULL,
        uploaded_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_attachments_uploaded_at DEFAULT SYSDATETIMEOFFSET(),
        source_type  NVARCHAR(100)    NOT NULL,
        source_id    UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_attachments PRIMARY KEY (id),
        CONSTRAINT UQ_attachments_storage_key UNIQUE (storage_key),
        CONSTRAINT CK_attachments_size CHECK (size_bytes IS NULL OR size_bytes >= 0),
        CONSTRAINT FK_attachments_uploaded_by FOREIGN KEY (uploaded_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - record_archive_events (no permanent deletion through the UI)
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.record_archive_events', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.record_archive_events (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_record_archive_events_id DEFAULT NEWID(),
        entity_type  NVARCHAR(100)    NOT NULL,
        entity_id    UNIQUEIDENTIFIER NOT NULL,
        action       NVARCHAR(20)     NOT NULL,
        actor_id     UNIQUEIDENTIFIER NULL,
        occurred_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_record_archive_events_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        reason       NVARCHAR(1000)   NULL,
        CONSTRAINT PK_record_archive_events PRIMARY KEY (id),
        CONSTRAINT CK_record_archive_events_action CHECK (action IN (N'archive', N'restore')),
        CONSTRAINT FK_record_archive_events_actor FOREIGN KEY (actor_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* ---------------------------------------------------------------------------
   006 - system_settings (authorized settings only)
   NOTE: "key" is a reserved word in T-SQL, so it is bracketed as [key].
   --------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.system_settings (
        [key]       NVARCHAR(200)    NOT NULL,
        value       NVARCHAR(MAX)    NOT NULL,
        updated_by  UNIQUEIDENTIFIER NULL,
        updated_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_system_settings_updated_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_system_settings PRIMARY KEY ([key]),
        CONSTRAINT CK_system_settings_value CHECK (ISJSON(value) = 1),
        CONSTRAINT FK_system_settings_updated_by FOREIGN KEY (updated_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* ===========================================================================
   SEED DATA (from 007_security_seed.sql). Idempotent inserts.
   =========================================================================== */

/* 007 - roles (11) */
INSERT INTO dbo.roles (role_code, role_name)
SELECT v.role_code, v.role_name
FROM (VALUES
    (N'ceo', N'CEO'),
    (N'general_manager', N'General Manager'),
    (N'operations_manager', N'Operations Manager'),
    (N'assistant_operations_manager', N'Assistant Operations Manager'),
    (N'finance_manager', N'Finance Manager'),
    (N'assistant_finance_manager', N'Assistant Finance Manager'),
    (N'marketing_manager', N'Marketing Manager'),
    (N'assistant_marketing_manager', N'Assistant Marketing Manager'),
    (N'procurement_inventory_manager', N'Procurement and Inventory Manager'),
    (N'assistant_procurement_inventory_manager', N'Assistant Procurement and Inventory Manager'),
    (N'staff', N'Staff')
) AS v (role_code, role_name)
WHERE NOT EXISTS (SELECT 1 FROM dbo.roles r WHERE r.role_code = v.role_code);
GO

/* 007 + 033 - permissions (29 codes: 28 from 007, plus request_adjustment from 033) */
INSERT INTO dbo.permissions (permission_code, description)
SELECT v.permission_code, v.description
FROM (VALUES
    (N'manage_accounts', N'Create or deactivate employee accounts'),
    (N'manage_roles', N'Assign, change, or revoke roles'),
    (N'submit_requisition', N'Submit a requisition'),
    (N'approve_requisition', N'Approve or reject requisition lines'),
    (N'fulfill_requisition', N'Fulfill requisition lines'),
    (N'request_requisition_cancel', N'Request cancellation of a requisition'),
    (N'receive_stock', N'Record stock received'),
    (N'issue_stock', N'Issue stock to requisitions'),
    (N'adjust_stock', N'Request or approve stock adjustments'),
    (N'count_stock', N'Perform stocktaking'),
    (N'dispose_stock', N'Dispose of stock'),
    (N'configure_thresholds', N'Set low-stock and bulk thresholds'),
    (N'submit_repf', N'Create and submit replenishment forms'),
    (N'review_repf', N'Review and approve replenishment forms'),
    (N'manage_suppliers', N'Manage supplier master data'),
    (N'issue_po', N'Issue, amend, or cancel purchase orders'),
    (N'receive_delivery', N'Receive deliveries'),
    (N'inspect_delivery', N'Inspect deliveries and record discrepancies'),
    (N'finalize_delivery', N'Finalize deliveries'),
    (N'resolve_discrepancy', N'Resolve delivery discrepancies'),
    (N'correct_delivery', N'Request finalized delivery corrections'),
    (N'approve_correction', N'Approve delivery corrections'),
    (N'review_invoice', N'Review invoice mismatches and approve financial matters'),
    (N'view_reports', N'View reports'),
    (N'export_reports', N'Export reports'),
    (N'archive_record', N'Archive eligible records'),
    (N'restore_record', N'Restore archived records'),
    (N'manage_settings', N'Change system settings'),
    (N'request_adjustment', N'Ask for a stock adjustment, to be approved by a higher-up')
) AS v (permission_code, description)
WHERE NOT EXISTS (SELECT 1 FROM dbo.permissions p WHERE p.permission_code = v.permission_code);
GO

/* Default CEO account (login name: admin). Idempotent. The password hash is PBKDF2, set by the app in C#. */
IF NOT EXISTS (SELECT 1 FROM dbo.profiles WHERE email = N'admin')
BEGIN
    INSERT INTO dbo.profiles (full_name, email, account_status)
    VALUES (N'CEO Administrator', N'admin', N'active');
END
GO

/* Assign the CEO role to the default CEO account. */
INSERT INTO dbo.user_roles (user_id, role_id)
SELECT p.id, r.id
FROM dbo.profiles p
CROSS JOIN dbo.roles r
WHERE p.email = N'admin'
  AND r.role_code = N'ceo'
  AND NOT EXISTS (SELECT 1 FROM dbo.user_roles ur WHERE ur.user_id = p.id AND ur.role_id = r.id);
GO

/* role_permissions: CEO receives ALL permissions (owner decision). */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM dbo.roles r
CROSS JOIN dbo.permissions p
WHERE r.role_code = N'ceo'
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO

/* role_permissions: request_adjustment for every active role (migration 033, step 2). */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM dbo.roles r
CROSS JOIN dbo.permissions p
WHERE r.active = 1
  AND p.permission_code = N'request_adjustment'
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO

/* role_permissions: manager and assistant links from migrations 020, 022, 031, 033 and 035.
   Assistants copy their manager's permissions (022 and 033). Removals from 035 are already applied:
   submit_repf is kept only for procurement, its assistant, and the CEO. */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM (VALUES
    (N'general_manager', N'approve_requisition'),
    (N'general_manager', N'fulfill_requisition'),
    (N'general_manager', N'view_reports'),
    (N'general_manager', N'adjust_stock'),
    (N'operations_manager', N'submit_requisition'),
    (N'operations_manager', N'approve_requisition'),
    (N'operations_manager', N'fulfill_requisition'),
    (N'operations_manager', N'request_requisition_cancel'),
    (N'operations_manager', N'review_repf'),
    (N'operations_manager', N'view_reports'),
    (N'operations_manager', N'adjust_stock'),
    (N'assistant_operations_manager', N'submit_requisition'),
    (N'assistant_operations_manager', N'approve_requisition'),
    (N'assistant_operations_manager', N'fulfill_requisition'),
    (N'assistant_operations_manager', N'request_requisition_cancel'),
    (N'assistant_operations_manager', N'review_repf'),
    (N'assistant_operations_manager', N'view_reports'),
    (N'assistant_operations_manager', N'adjust_stock'),
    (N'finance_manager', N'review_invoice'),
    (N'finance_manager', N'approve_correction'),
    (N'finance_manager', N'view_reports'),
    (N'finance_manager', N'export_reports'),
    (N'finance_manager', N'adjust_stock'),
    (N'assistant_finance_manager', N'review_invoice'),
    (N'assistant_finance_manager', N'approve_correction'),
    (N'assistant_finance_manager', N'view_reports'),
    (N'assistant_finance_manager', N'export_reports'),
    (N'assistant_finance_manager', N'adjust_stock'),
    (N'marketing_manager', N'submit_requisition'),
    (N'marketing_manager', N'view_reports'),
    (N'marketing_manager', N'adjust_stock'),
    (N'assistant_marketing_manager', N'submit_requisition'),
    (N'assistant_marketing_manager', N'view_reports'),
    (N'assistant_marketing_manager', N'adjust_stock'),
    (N'procurement_inventory_manager', N'submit_repf'),
    (N'procurement_inventory_manager', N'adjust_stock'),
    (N'assistant_procurement_inventory_manager', N'submit_repf'),
    (N'assistant_procurement_inventory_manager', N'adjust_stock')
) AS v (role_code, permission_code)
JOIN dbo.roles r ON r.role_code = v.role_code
JOIN dbo.permissions p ON p.permission_code = v.permission_code
WHERE NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO

/* ===========================================================================
   MIGRATIONS 002 TO 005 AND LATER CHANGES FROM 014 TO 035 (tables and columns)
   Translated to SQL Server. Functions, triggers, policies, and cron jobs are not
   translated here; they are listed as open items in the project save-state.
   =========================================================================== */

/* 002 - units_of_measure */
IF OBJECT_ID(N'dbo.units_of_measure', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.units_of_measure (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_units_of_measure_id DEFAULT NEWID(),
        unit_code     NVARCHAR(50)     NOT NULL,
        display_name  NVARCHAR(100)    NOT NULL,
        dimension     NVARCHAR(50)     NOT NULL,
        CONSTRAINT PK_units_of_measure PRIMARY KEY (id),
        CONSTRAINT UQ_units_of_measure_code UNIQUE (unit_code)
    );
END
GO

/* 002 - inventory_items */
IF OBJECT_ID(N'dbo.inventory_items', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.inventory_items (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_inventory_items_id DEFAULT NEWID(),
        item_code     NVARCHAR(100)    NOT NULL,
        name          NVARCHAR(200)    NOT NULL,
        category      NVARCHAR(100)    NULL,
        base_unit_id  UNIQUEIDENTIFIER NOT NULL,
        active        BIT              NOT NULL CONSTRAINT DF_inventory_items_active DEFAULT 1,
        CONSTRAINT PK_inventory_items PRIMARY KEY (id),
        CONSTRAINT UQ_inventory_items_code UNIQUE (item_code),
        CONSTRAINT FK_inventory_items_base_unit FOREIGN KEY (base_unit_id) REFERENCES dbo.units_of_measure (id)
    );
END
GO

/* 002 - item_units */
IF OBJECT_ID(N'dbo.item_units', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.item_units (
        id                   UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_item_units_id DEFAULT NEWID(),
        item_id              UNIQUEIDENTIFIER NOT NULL,
        unit_id              UNIQUEIDENTIFIER NOT NULL,
        conversion_to_base   DECIMAL(12,4)    NOT NULL,
        CONSTRAINT PK_item_units PRIMARY KEY (id),
        CONSTRAINT UQ_item_units_item_unit UNIQUE (item_id, unit_id),
        CONSTRAINT CK_item_units_conversion CHECK (conversion_to_base > 0),
        CONSTRAINT FK_item_units_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_item_units_unit FOREIGN KEY (unit_id) REFERENCES dbo.units_of_measure (id)
    );
END
GO

/* 002 - inventory_batches (created before stock tables that reference it) */
IF OBJECT_ID(N'dbo.inventory_batches', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.inventory_batches (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_inventory_batches_id DEFAULT NEWID(),
        item_id       UNIQUEIDENTIFIER NOT NULL,
        batch_number  NVARCHAR(100)    NOT NULL,
        received_at   DATETIMEOFFSET   NOT NULL CONSTRAINT DF_inventory_batches_received_at DEFAULT SYSDATETIMEOFFSET(),
        expiry_date   DATE             NULL,
        status        NVARCHAR(50)     NOT NULL CONSTRAINT DF_inventory_batches_status DEFAULT N'available',
        CONSTRAINT PK_inventory_batches PRIMARY KEY (id),
        CONSTRAINT UQ_inventory_batches_item_batch UNIQUE (item_id, batch_number),
        CONSTRAINT FK_inventory_batches_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id)
    );
END
GO

/* 002 - inventory_thresholds (minimum, target, and bulk thresholds in base units) */
IF OBJECT_ID(N'dbo.inventory_thresholds', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.inventory_thresholds (
        item_id              UNIQUEIDENTIFIER NOT NULL,
        minimum_qty_base     DECIMAL(12,4)    NOT NULL CONSTRAINT DF_inventory_thresholds_min DEFAULT 0,
        target_qty_base      DECIMAL(12,4)    NOT NULL CONSTRAINT DF_inventory_thresholds_target DEFAULT 0,
        bulk_threshold_base  DECIMAL(12,4)    NULL,
        updated_by           UNIQUEIDENTIFIER NULL,
        updated_at           DATETIMEOFFSET   NOT NULL CONSTRAINT DF_inventory_thresholds_updated_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_inventory_thresholds PRIMARY KEY (item_id),
        CONSTRAINT FK_inventory_thresholds_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_inventory_thresholds_updated_by FOREIGN KEY (updated_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 002 - suppliers */
IF OBJECT_ID(N'dbo.suppliers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.suppliers (
        id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_suppliers_id DEFAULT NEWID(),
        supplier_code  NVARCHAR(100)    NOT NULL,
        name           NVARCHAR(200)    NOT NULL,
        contacts       NVARCHAR(500)    NULL,
        active         BIT              NOT NULL CONSTRAINT DF_suppliers_active DEFAULT 1,
        CONSTRAINT PK_suppliers PRIMARY KEY (id),
        CONSTRAINT UQ_suppliers_code UNIQUE (supplier_code)
    );
END
GO

/* 002 - supplier_items */
IF OBJECT_ID(N'dbo.supplier_items', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.supplier_items (
        id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_supplier_items_id DEFAULT NEWID(),
        supplier_id        UNIQUEIDENTIFIER NOT NULL,
        item_id            UNIQUEIDENTIFIER NOT NULL,
        supplier_item_code NVARCHAR(100)    NULL,
        quoted_price       DECIMAL(12,2)    NULL,
        currency           NVARCHAR(3)      NOT NULL CONSTRAINT DF_supplier_items_currency DEFAULT N'PHP',
        effective_from     DATE             NULL,
        effective_to       DATE             NULL,
        CONSTRAINT PK_supplier_items PRIMARY KEY (id),
        CONSTRAINT FK_supplier_items_supplier FOREIGN KEY (supplier_id) REFERENCES dbo.suppliers (id),
        CONSTRAINT FK_supplier_items_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id)
    );
END
GO

/* 003 - inventory_movements (stock ledger: positive = in, negative = out) */
IF OBJECT_ID(N'dbo.inventory_movements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.inventory_movements (
        id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_inventory_movements_id DEFAULT NEWID(),
        item_id        UNIQUEIDENTIFIER NOT NULL,
        batch_id       UNIQUEIDENTIFIER NULL,
        movement_type  NVARCHAR(30)     NOT NULL,
        qty_base       DECIMAL(12,4)    NOT NULL,
        occurred_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_inventory_movements_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        source_type    NVARCHAR(100)    NOT NULL,
        source_id      UNIQUEIDENTIFIER NULL,
        actor_id       UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_inventory_movements PRIMARY KEY (id),
        CONSTRAINT CK_inventory_movements_type CHECK (movement_type IN (N'receipt', N'issue', N'return', N'adjustment', N'disposal', N'correction')),
        CONSTRAINT CK_inventory_movements_qty CHECK (qty_base <> 0),
        CONSTRAINT FK_inventory_movements_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_inventory_movements_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id),
        CONSTRAINT FK_inventory_movements_actor FOREIGN KEY (actor_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* 003 - stocktaking_sessions */
IF OBJECT_ID(N'dbo.stocktaking_sessions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.stocktaking_sessions (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_stocktaking_sessions_id DEFAULT NEWID(),
        session_type  NVARCHAR(30)     NOT NULL,
        started_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_stocktaking_sessions_started_at DEFAULT SYSDATETIMEOFFSET(),
        closed_at     DATETIMEOFFSET   NULL,
        created_by    UNIQUEIDENTIFIER NULL,
        status        NVARCHAR(30)     NOT NULL CONSTRAINT DF_stocktaking_sessions_status DEFAULT N'open',
        CONSTRAINT PK_stocktaking_sessions PRIMARY KEY (id),
        CONSTRAINT CK_stocktaking_sessions_type CHECK (session_type IN (N'weekly', N'spot_check', N'recount')),
        CONSTRAINT FK_stocktaking_sessions_created_by FOREIGN KEY (created_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 003 - stocktaking_lines (initial count and recount kept separate) */
IF OBJECT_ID(N'dbo.stocktaking_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.stocktaking_lines (
        id                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_stocktaking_lines_id DEFAULT NEWID(),
        session_id          UNIQUEIDENTIFIER NOT NULL,
        item_id             UNIQUEIDENTIFIER NOT NULL,
        counted_qty_base    DECIMAL(12,4)    NULL,
        counted_by          UNIQUEIDENTIFIER NULL,
        recount_qty_base    DECIMAL(12,4)    NULL,
        recounted_by        UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_stocktaking_lines PRIMARY KEY (id),
        CONSTRAINT FK_stocktaking_lines_session FOREIGN KEY (session_id) REFERENCES dbo.stocktaking_sessions (id),
        CONSTRAINT FK_stocktaking_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_stocktaking_lines_counted_by FOREIGN KEY (counted_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_stocktaking_lines_recounted_by FOREIGN KEY (recounted_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 003 - inventory_adjustments (approval flow in 021 and 033; status values pending, approved, rejected) */
IF OBJECT_ID(N'dbo.inventory_adjustments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.inventory_adjustments (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_inventory_adjustments_id DEFAULT NEWID(),
        item_id         UNIQUEIDENTIFIER NOT NULL,
        batch_id        UNIQUEIDENTIFIER NULL,
        qty_delta_base  DECIMAL(12,4)    NOT NULL,
        reason          NVARCHAR(500)    NOT NULL,
        requested_by    UNIQUEIDENTIFIER NULL,
        approved_by     UNIQUEIDENTIFIER NULL,
        status          NVARCHAR(30)     NOT NULL CONSTRAINT DF_inventory_adjustments_status DEFAULT N'pending',
        CONSTRAINT PK_inventory_adjustments PRIMARY KEY (id),
        CONSTRAINT CK_inventory_adjustments_qty CHECK (qty_delta_base <> 0),
        CONSTRAINT FK_inventory_adjustments_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_inventory_adjustments_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id),
        CONSTRAINT FK_inventory_adjustments_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_inventory_adjustments_approved_by FOREIGN KEY (approved_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 003 - disposals */
IF OBJECT_ID(N'dbo.disposals', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.disposals (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_disposals_id DEFAULT NEWID(),
        batch_id        UNIQUEIDENTIFIER NOT NULL,
        qty_base        DECIMAL(12,4)    NOT NULL,
        reason          NVARCHAR(500)    NOT NULL,
        authorized_by   UNIQUEIDENTIFIER NULL,
        disposed_by     UNIQUEIDENTIFIER NULL,
        disposed_at     DATETIMEOFFSET   NOT NULL CONSTRAINT DF_disposals_disposed_at DEFAULT SYSDATETIMEOFFSET(),
        evidence_ref    NVARCHAR(500)    NULL,
        CONSTRAINT PK_disposals PRIMARY KEY (id),
        CONSTRAINT CK_disposals_qty CHECK (qty_base > 0),
        CONSTRAINT FK_disposals_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id),
        CONSTRAINT FK_disposals_authorized_by FOREIGN KEY (authorized_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_disposals_disposed_by FOREIGN KEY (disposed_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 004 - requisitions (purpose and remarks from migration 027) */
IF OBJECT_ID(N'dbo.requisitions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisitions (
        id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisitions_id DEFAULT NEWID(),
        requisition_code   NVARCHAR(100)    NOT NULL,
        requester_id       UNIQUEIDENTIFIER NOT NULL,
        status             NVARCHAR(50)     NOT NULL CONSTRAINT DF_requisitions_status DEFAULT N'submitted',
        submitted_at       DATETIMEOFFSET   NULL,
        created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisitions_created_at DEFAULT SYSDATETIMEOFFSET(),
        purpose            NVARCHAR(30)     NULL,
        remarks            NVARCHAR(500)    NULL,
        CONSTRAINT PK_requisitions PRIMARY KEY (id),
        CONSTRAINT UQ_requisitions_code UNIQUE (requisition_code),
        CONSTRAINT CK_requisitions_purpose CHECK (purpose IS NULL OR purpose IN (N'operations', N'sales_service', N'marketing', N'events', N'other')),
        CONSTRAINT CK_requisitions_remarks CHECK (remarks IS NULL OR LEN(remarks) <= 500),
        CONSTRAINT FK_requisitions_requester FOREIGN KEY (requester_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* 004 - requisition_lines */
IF OBJECT_ID(N'dbo.requisition_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_lines (
        id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_lines_id DEFAULT NEWID(),
        requisition_id        UNIQUEIDENTIFIER NOT NULL,
        item_id               UNIQUEIDENTIFIER NOT NULL,
        requested_qty_base    DECIMAL(12,4)    NOT NULL,
        fulfilled_qty_base    DECIMAL(12,4)    NOT NULL CONSTRAINT DF_requisition_lines_fulfilled DEFAULT 0,
        status                NVARCHAR(50)     NOT NULL CONSTRAINT DF_requisition_lines_status DEFAULT N'pending',
        CONSTRAINT PK_requisition_lines PRIMARY KEY (id),
        CONSTRAINT CK_requisition_lines_qty CHECK (requested_qty_base > 0),
        CONSTRAINT FK_requisition_lines_requisition FOREIGN KEY (requisition_id) REFERENCES dbo.requisitions (id),
        CONSTRAINT FK_requisition_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id)
    );
END
GO

/* 004 - requisition_approvals */
IF OBJECT_ID(N'dbo.requisition_approvals', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_approvals (
        id                       UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_approvals_id DEFAULT NEWID(),
        requisition_line_id      UNIQUEIDENTIFIER NOT NULL,
        decision                 NVARCHAR(20)     NOT NULL,
        approver_id              UNIQUEIDENTIFIER NULL,
        decided_at               DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisition_approvals_decided_at DEFAULT SYSDATETIMEOFFSET(),
        comment                  NVARCHAR(500)    NULL,
        CONSTRAINT PK_requisition_approvals PRIMARY KEY (id),
        CONSTRAINT CK_requisition_approvals_decision CHECK (decision IN (N'approved', N'rejected')),
        CONSTRAINT FK_requisition_approvals_line FOREIGN KEY (requisition_line_id) REFERENCES dbo.requisition_lines (id),
        CONSTRAINT FK_requisition_approvals_approver FOREIGN KEY (approver_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* 004 - requisition_fulfillments (receipt_confirmed_at from migration 027) */
IF OBJECT_ID(N'dbo.requisition_fulfillments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_fulfillments (
        id                     UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_fulfillments_id DEFAULT NEWID(),
        requisition_line_id    UNIQUEIDENTIFIER NOT NULL,
        qty_base               DECIMAL(12,4)    NOT NULL,
        fulfilled_by           UNIQUEIDENTIFIER NULL,
        fulfilled_at           DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisition_fulfillments_fulfilled_at DEFAULT SYSDATETIMEOFFSET(),
        receipt_confirmed_at   DATETIMEOFFSET   NULL,
        CONSTRAINT PK_requisition_fulfillments PRIMARY KEY (id),
        CONSTRAINT CK_requisition_fulfillments_qty CHECK (qty_base > 0),
        CONSTRAINT FK_requisition_fulfillments_line FOREIGN KEY (requisition_line_id) REFERENCES dbo.requisition_lines (id),
        CONSTRAINT FK_requisition_fulfillments_by FOREIGN KEY (fulfilled_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 004 - requisition_cancellations */
IF OBJECT_ID(N'dbo.requisition_cancellations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_cancellations (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_cancellations_id DEFAULT NEWID(),
        requisition_id  UNIQUEIDENTIFIER NOT NULL,
        requested_by    UNIQUEIDENTIFIER NULL,
        reason          NVARCHAR(500)    NOT NULL,
        decided_by      UNIQUEIDENTIFIER NULL,
        decision        NVARCHAR(20)     NULL,
        decided_at      DATETIMEOFFSET   NULL,
        CONSTRAINT PK_requisition_cancellations PRIMARY KEY (id),
        CONSTRAINT CK_requisition_cancellations_decision CHECK (decision IS NULL OR decision IN (N'approved', N'rejected')),
        CONSTRAINT FK_requisition_cancellations_requisition FOREIGN KEY (requisition_id) REFERENCES dbo.requisitions (id),
        CONSTRAINT FK_requisition_cancellations_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_requisition_cancellations_decided_by FOREIGN KEY (decided_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 004 - stock_reservations */
IF OBJECT_ID(N'dbo.stock_reservations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.stock_reservations (
        id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_stock_reservations_id DEFAULT NEWID(),
        requisition_line_id   UNIQUEIDENTIFIER NOT NULL,
        item_id               UNIQUEIDENTIFIER NOT NULL,
        batch_id              UNIQUEIDENTIFIER NULL,
        qty_base              DECIMAL(12,4)    NOT NULL,
        status                NVARCHAR(30)     NOT NULL CONSTRAINT DF_stock_reservations_status DEFAULT N'active',
        created_at            DATETIMEOFFSET   NOT NULL CONSTRAINT DF_stock_reservations_created_at DEFAULT SYSDATETIMEOFFSET(),
        released_at           DATETIMEOFFSET   NULL,
        CONSTRAINT PK_stock_reservations PRIMARY KEY (id),
        CONSTRAINT CK_stock_reservations_qty CHECK (qty_base > 0),
        CONSTRAINT FK_stock_reservations_line FOREIGN KEY (requisition_line_id) REFERENCES dbo.requisition_lines (id),
        CONSTRAINT FK_stock_reservations_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_stock_reservations_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id)
    );
END
GO

/* 030 - requisition_drafts (a draft is not a request until submitted) */
IF OBJECT_ID(N'dbo.requisition_drafts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_drafts (
        id                         UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_drafts_id DEFAULT NEWID(),
        requester_id               UNIQUEIDENTIFIER NOT NULL,
        item_id                    UNIQUEIDENTIFIER NOT NULL,
        qty_base                   DECIMAL(12,4)    NOT NULL,
        purpose                    NVARCHAR(30)     NULL,
        remarks                    NVARCHAR(500)    NULL,
        status                     NVARCHAR(20)     NOT NULL CONSTRAINT DF_requisition_drafts_status DEFAULT N'draft',
        submitted_requisition_id   UNIQUEIDENTIFIER NULL,
        updated_at                 DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisition_drafts_updated_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_requisition_drafts PRIMARY KEY (id),
        CONSTRAINT CK_requisition_drafts_qty CHECK (qty_base > 0),
        CONSTRAINT CK_requisition_drafts_purpose CHECK (purpose IS NULL OR purpose IN (N'operations', N'sales_service', N'marketing', N'events', N'other')),
        CONSTRAINT CK_requisition_drafts_remarks CHECK (remarks IS NULL OR LEN(remarks) <= 500),
        CONSTRAINT CK_requisition_drafts_status CHECK (status IN (N'draft', N'submitted', N'discarded')),
        CONSTRAINT FK_requisition_drafts_requester FOREIGN KEY (requester_id) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_requisition_drafts_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_requisition_drafts_submitted FOREIGN KEY (submitted_requisition_id) REFERENCES dbo.requisitions (id)
    );
END
GO

/* 005 - replenishment_forms (Restock Form, RepF) */
IF OBJECT_ID(N'dbo.replenishment_forms', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.replenishment_forms (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_replenishment_forms_id DEFAULT NEWID(),
        repf_code     NVARCHAR(100)    NOT NULL,
        created_by    UNIQUEIDENTIFIER NOT NULL,
        status        NVARCHAR(30)     NOT NULL CONSTRAINT DF_replenishment_forms_status DEFAULT N'draft',
        submitted_at  DATETIMEOFFSET   NULL,
        created_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_replenishment_forms_created_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_replenishment_forms PRIMARY KEY (id),
        CONSTRAINT UQ_replenishment_forms_code UNIQUE (repf_code),
        CONSTRAINT FK_replenishment_forms_created_by FOREIGN KEY (created_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 005 - replenishment_lines */
IF OBJECT_ID(N'dbo.replenishment_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.replenishment_lines (
        id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_replenishment_lines_id DEFAULT NEWID(),
        repf_id               UNIQUEIDENTIFIER NOT NULL,
        item_id               UNIQUEIDENTIFIER NOT NULL,
        requested_qty_base    DECIMAL(12,4)    NOT NULL,
        status                NVARCHAR(30)     NOT NULL CONSTRAINT DF_replenishment_lines_status DEFAULT N'pending',
        CONSTRAINT PK_replenishment_lines PRIMARY KEY (id),
        CONSTRAINT CK_replenishment_lines_qty CHECK (requested_qty_base > 0),
        CONSTRAINT FK_replenishment_lines_repf FOREIGN KEY (repf_id) REFERENCES dbo.replenishment_forms (id),
        CONSTRAINT FK_replenishment_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id)
    );
END
GO

/* 005 - replenishment_revisions */
IF OBJECT_ID(N'dbo.replenishment_revisions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.replenishment_revisions (
        id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_replenishment_revisions_id DEFAULT NEWID(),
        repf_id          UNIQUEIDENTIFIER NOT NULL,
        revision_no      INT              NOT NULL,
        requested_by     UNIQUEIDENTIFIER NULL,
        decision_by      UNIQUEIDENTIFIER NULL,
        before_after_ref NVARCHAR(500)    NULL,
        status           NVARCHAR(30)     NOT NULL CONSTRAINT DF_replenishment_revisions_status DEFAULT N'submitted',
        occurred_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_replenishment_revisions_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_replenishment_revisions PRIMARY KEY (id),
        CONSTRAINT UQ_replenishment_revisions_no UNIQUE (repf_id, revision_no),
        CONSTRAINT FK_replenishment_revisions_repf FOREIGN KEY (repf_id) REFERENCES dbo.replenishment_forms (id),
        CONSTRAINT FK_replenishment_revisions_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_replenishment_revisions_decision_by FOREIGN KEY (decision_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 005 + 023 - purchase_orders (status values from migration 023) */
IF OBJECT_ID(N'dbo.purchase_orders', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.purchase_orders (
        id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_purchase_orders_id DEFAULT NEWID(),
        po_code       NVARCHAR(100)    NOT NULL,
        supplier_id   UNIQUEIDENTIFIER NOT NULL,
        status        NVARCHAR(30)     NOT NULL CONSTRAINT DF_purchase_orders_status DEFAULT N'draft',
        issued_at     DATETIMEOFFSET   NULL,
        promised_at   DATETIMEOFFSET   NULL,
        created_by    UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_purchase_orders PRIMARY KEY (id),
        CONSTRAINT UQ_purchase_orders_code UNIQUE (po_code),
        CONSTRAINT CK_purchase_orders_status CHECK (status IN (N'draft', N'issued', N'supplier_confirmed', N'partially_delivered', N'closed', N'cancelled')),
        CONSTRAINT FK_purchase_orders_supplier FOREIGN KEY (supplier_id) REFERENCES dbo.suppliers (id),
        CONSTRAINT FK_purchase_orders_created_by FOREIGN KEY (created_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 005 - purchase_order_lines */
IF OBJECT_ID(N'dbo.purchase_order_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.purchase_order_lines (
        id                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_purchase_order_lines_id DEFAULT NEWID(),
        po_id               UNIQUEIDENTIFIER NOT NULL,
        item_id             UNIQUEIDENTIFIER NOT NULL,
        ordered_qty_base    DECIMAL(12,4)    NOT NULL,
        unit_price          DECIMAL(12,2)    NULL,
        currency            NVARCHAR(3)      NOT NULL CONSTRAINT DF_purchase_order_lines_currency DEFAULT N'PHP',
        status              NVARCHAR(30)     NOT NULL CONSTRAINT DF_purchase_order_lines_status DEFAULT N'open',
        CONSTRAINT PK_purchase_order_lines PRIMARY KEY (id),
        CONSTRAINT CK_purchase_order_lines_qty CHECK (ordered_qty_base > 0),
        CONSTRAINT FK_purchase_order_lines_po FOREIGN KEY (po_id) REFERENCES dbo.purchase_orders (id),
        CONSTRAINT FK_purchase_order_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id)
    );
END
GO

/* 005 - replenishment_po_allocations */
IF OBJECT_ID(N'dbo.replenishment_po_allocations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.replenishment_po_allocations (
        id                      UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_replenishment_po_allocations_id DEFAULT NEWID(),
        replenishment_line_id   UNIQUEIDENTIFIER NOT NULL,
        po_line_id              UNIQUEIDENTIFIER NOT NULL,
        allocated_qty_base      DECIMAL(12,4)    NOT NULL,
        CONSTRAINT PK_replenishment_po_allocations PRIMARY KEY (id),
        CONSTRAINT CK_replenishment_po_allocations_qty CHECK (allocated_qty_base > 0),
        CONSTRAINT FK_replenishment_po_allocations_line FOREIGN KEY (replenishment_line_id) REFERENCES dbo.replenishment_lines (id),
        CONSTRAINT FK_replenishment_po_allocations_po_line FOREIGN KEY (po_line_id) REFERENCES dbo.purchase_order_lines (id)
    );
END
GO

/* 005 - purchase_order_events */
IF OBJECT_ID(N'dbo.purchase_order_events', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.purchase_order_events (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_purchase_order_events_id DEFAULT NEWID(),
        po_id        UNIQUEIDENTIFIER NOT NULL,
        event_type   NVARCHAR(100)    NOT NULL,
        actor_id     UNIQUEIDENTIFIER NULL,
        occurred_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_purchase_order_events_occurred_at DEFAULT SYSDATETIMEOFFSET(),
        details_ref  NVARCHAR(500)    NULL,
        CONSTRAINT PK_purchase_order_events PRIMARY KEY (id),
        CONSTRAINT FK_purchase_order_events_po FOREIGN KEY (po_id) REFERENCES dbo.purchase_orders (id),
        CONSTRAINT FK_purchase_order_events_actor FOREIGN KEY (actor_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* 025 + 029 - purchase_order_change_requests (applied_at from 029) */
IF OBJECT_ID(N'dbo.purchase_order_change_requests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.purchase_order_change_requests (
        id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_po_change_requests_id DEFAULT NEWID(),
        po_id          UNIQUEIDENTIFIER NOT NULL,
        change_type    NVARCHAR(20)     NOT NULL,
        reason         NVARCHAR(500)    NOT NULL,
        requested_by   UNIQUEIDENTIFIER NOT NULL,
        requested_at   DATETIMEOFFSET   NOT NULL CONSTRAINT DF_po_change_requests_requested_at DEFAULT SYSDATETIMEOFFSET(),
        decision       NVARCHAR(20)     NOT NULL CONSTRAINT DF_po_change_requests_decision DEFAULT N'pending',
        decided_by     UNIQUEIDENTIFIER NULL,
        decided_at     DATETIMEOFFSET   NULL,
        decision_note  NVARCHAR(500)    NULL,
        applied_at     DATETIMEOFFSET   NULL,
        CONSTRAINT PK_purchase_order_change_requests PRIMARY KEY (id),
        CONSTRAINT CK_po_change_requests_type CHECK (change_type IN (N'amendment', N'cancellation')),
        CONSTRAINT CK_po_change_requests_reason CHECK (LEN(LTRIM(RTRIM(reason))) > 0),
        CONSTRAINT CK_po_change_requests_decision CHECK (decision IN (N'pending', N'approved', N'rejected')),
        CONSTRAINT FK_po_change_requests_po FOREIGN KEY (po_id) REFERENCES dbo.purchase_orders (id),
        CONSTRAINT FK_po_change_requests_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_po_change_requests_decided_by FOREIGN KEY (decided_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 025 - one open change request per order (SQL Server filtered unique index) */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_po_change_one_pending' AND object_id = OBJECT_ID(N'dbo.purchase_order_change_requests'))
    CREATE UNIQUE INDEX UX_po_change_one_pending ON dbo.purchase_order_change_requests (po_id) WHERE decision = N'pending';
GO

/* 005 + 026 - deliveries (finalized_at and finalized_by from migration 026) */
IF OBJECT_ID(N'dbo.deliveries', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.deliveries (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_deliveries_id DEFAULT NEWID(),
        delivery_code   NVARCHAR(100)    NOT NULL,
        po_id           UNIQUEIDENTIFIER NOT NULL,
        received_by     UNIQUEIDENTIFIER NULL,
        received_at     DATETIMEOFFSET   NOT NULL CONSTRAINT DF_deliveries_received_at DEFAULT SYSDATETIMEOFFSET(),
        status          NVARCHAR(30)     NOT NULL CONSTRAINT DF_deliveries_status DEFAULT N'receiving',
        finalized_at    DATETIMEOFFSET   NULL,
        finalized_by    UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_deliveries PRIMARY KEY (id),
        CONSTRAINT UQ_deliveries_code UNIQUE (delivery_code),
        CONSTRAINT FK_deliveries_po FOREIGN KEY (po_id) REFERENCES dbo.purchase_orders (id),
        CONSTRAINT FK_deliveries_received_by FOREIGN KEY (received_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_deliveries_finalized_by FOREIGN KEY (finalized_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 005 - delivery_lines */
IF OBJECT_ID(N'dbo.delivery_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_lines (
        id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_lines_id DEFAULT NEWID(),
        delivery_id           UNIQUEIDENTIFIER NOT NULL,
        po_line_id            UNIQUEIDENTIFIER NOT NULL,
        item_id               UNIQUEIDENTIFIER NOT NULL,
        qty_received_base     DECIMAL(12,4)    NOT NULL,
        qty_accepted_base     DECIMAL(12,4)    NOT NULL CONSTRAINT DF_delivery_lines_accepted DEFAULT 0,
        qty_rejected_base     DECIMAL(12,4)    NOT NULL CONSTRAINT DF_delivery_lines_rejected DEFAULT 0,
        batch_id              UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_delivery_lines PRIMARY KEY (id),
        CONSTRAINT CK_delivery_lines_received CHECK (qty_received_base >= 0),
        CONSTRAINT CK_delivery_lines_accepted CHECK (qty_accepted_base >= 0),
        CONSTRAINT CK_delivery_lines_rejected CHECK (qty_rejected_base >= 0),
        CONSTRAINT CK_delivery_lines_totals CHECK (qty_accepted_base + qty_rejected_base <= qty_received_base),
        CONSTRAINT FK_delivery_lines_delivery FOREIGN KEY (delivery_id) REFERENCES dbo.deliveries (id),
        CONSTRAINT FK_delivery_lines_po_line FOREIGN KEY (po_line_id) REFERENCES dbo.purchase_order_lines (id),
        CONSTRAINT FK_delivery_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_delivery_lines_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id)
    );
END
GO

/* 005 - delivery_inspections */
IF OBJECT_ID(N'dbo.delivery_inspections', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_inspections (
        id                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_inspections_id DEFAULT NEWID(),
        delivery_line_id    UNIQUEIDENTIFIER NOT NULL,
        condition_text      NVARCHAR(100)    NOT NULL,
        inspected_by        UNIQUEIDENTIFIER NULL,
        inspected_at        DATETIMEOFFSET   NOT NULL CONSTRAINT DF_delivery_inspections_inspected_at DEFAULT SYSDATETIMEOFFSET(),
        notes               NVARCHAR(500)    NULL,
        CONSTRAINT PK_delivery_inspections PRIMARY KEY (id),
        CONSTRAINT FK_delivery_inspections_line FOREIGN KEY (delivery_line_id) REFERENCES dbo.delivery_lines (id),
        CONSTRAINT FK_delivery_inspections_by FOREIGN KEY (inspected_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 005 - delivery_discrepancies */
IF OBJECT_ID(N'dbo.delivery_discrepancies', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_discrepancies (
        id                   UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_discrepancies_id DEFAULT NEWID(),
        delivery_line_id     UNIQUEIDENTIFIER NOT NULL,
        discrepancy_type     NVARCHAR(30)     NOT NULL,
        qty_base             DECIMAL(12,4)    NOT NULL,
        status               NVARCHAR(30)     NOT NULL CONSTRAINT DF_delivery_discrepancies_status DEFAULT N'open',
        description          NVARCHAR(1000)   NULL,
        resolved_at          DATETIMEOFFSET   NULL,
        CONSTRAINT PK_delivery_discrepancies PRIMARY KEY (id),
        CONSTRAINT CK_delivery_discrepancies_type CHECK (discrepancy_type IN (N'shortage', N'damage', N'substitution', N'other')),
        CONSTRAINT CK_delivery_discrepancies_qty CHECK (qty_base > 0),
        CONSTRAINT FK_delivery_discrepancies_line FOREIGN KEY (delivery_line_id) REFERENCES dbo.delivery_lines (id)
    );
END
GO

/* 005 - supplier_returns */
IF OBJECT_ID(N'dbo.supplier_returns', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.supplier_returns (
        id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_supplier_returns_id DEFAULT NEWID(),
        discrepancy_id UNIQUEIDENTIFIER NOT NULL,
        qty_base       DECIMAL(12,4)    NOT NULL,
        status         NVARCHAR(40)     NOT NULL CONSTRAINT DF_supplier_returns_status DEFAULT N'rejected',
        scheduled_at   DATETIMEOFFSET   NULL,
        returned_at    DATETIMEOFFSET   NULL,
        evidence_ref   NVARCHAR(500)    NULL,
        CONSTRAINT PK_supplier_returns PRIMARY KEY (id),
        CONSTRAINT CK_supplier_returns_qty CHECK (qty_base > 0),
        CONSTRAINT FK_supplier_returns_discrepancy FOREIGN KEY (discrepancy_id) REFERENCES dbo.delivery_discrepancies (id)
    );
END
GO

/* 005 - supplier_credits */
IF OBJECT_ID(N'dbo.supplier_credits', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.supplier_credits (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_supplier_credits_id DEFAULT NEWID(),
        discrepancy_id  UNIQUEIDENTIFIER NOT NULL,
        credit_type     NVARCHAR(100)    NOT NULL,
        amount          DECIMAL(12,2)    NOT NULL,
        currency        NVARCHAR(3)      NOT NULL CONSTRAINT DF_supplier_credits_currency DEFAULT N'PHP',
        reference       NVARCHAR(200)    NULL,
        status          NVARCHAR(30)     NOT NULL CONSTRAINT DF_supplier_credits_status DEFAULT N'pending',
        CONSTRAINT PK_supplier_credits PRIMARY KEY (id),
        CONSTRAINT CK_supplier_credits_amount CHECK (amount > 0),
        CONSTRAINT FK_supplier_credits_discrepancy FOREIGN KEY (discrepancy_id) REFERENCES dbo.delivery_discrepancies (id)
    );
END
GO

/* 005 - delivery_corrections (decision values from migration 026) */
IF OBJECT_ID(N'dbo.delivery_corrections', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_corrections (
        id                        UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_corrections_id DEFAULT NEWID(),
        delivery_id               UNIQUEIDENTIFIER NOT NULL,
        requested_by              UNIQUEIDENTIFIER NULL,
        reason                    NVARCHAR(500)    NOT NULL,
        decision_by               UNIQUEIDENTIFIER NULL,
        decision                  NVARCHAR(20)     NULL,
        decided_at                DATETIMEOFFSET   NULL,
        resulting_adjustment_id   UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_delivery_corrections PRIMARY KEY (id),
        CONSTRAINT CK_delivery_corrections_decision CHECK (decision IS NULL OR decision IN (N'approved', N'rejected')),
        CONSTRAINT FK_delivery_corrections_delivery FOREIGN KEY (delivery_id) REFERENCES dbo.deliveries (id),
        CONSTRAINT FK_delivery_corrections_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_delivery_corrections_decision_by FOREIGN KEY (decision_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_delivery_corrections_adjustment FOREIGN KEY (resulting_adjustment_id) REFERENCES dbo.inventory_adjustments (id)
    );
END
GO

/* 031 / 034 - sequence for Restock Form codes (REPF-0001, REPF-0002, ...) */
IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'repf_code_seq' AND schema_id = SCHEMA_ID(N'dbo'))
    CREATE SEQUENCE dbo.repf_code_seq AS INT START WITH 1 INCREMENT BY 1;
GO

/* ===========================================================================
   MIGRATIONS 036 TO 056 (tables, columns, indexes, permissions, seed links)
   Business logic from Postgres functions and triggers is NOT in this file.
   See the business-rule notes in PROJECT_SAVE_STATE.md (Batch 8).
   =========================================================================== */

/* 036 - stocktaking_participants (auth.users replaced by dbo.profiles) */
IF OBJECT_ID(N'dbo.stocktaking_participants', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.stocktaking_participants (
        session_id  UNIQUEIDENTIFIER NOT NULL,
        user_id     UNIQUEIDENTIFIER NOT NULL,
        joined_at   DATETIMEOFFSET   NOT NULL CONSTRAINT DF_stocktaking_participants_joined_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_stocktaking_participants PRIMARY KEY (session_id, user_id),
        CONSTRAINT FK_stocktaking_participants_session FOREIGN KEY (session_id) REFERENCES dbo.stocktaking_sessions (id),
        CONSTRAINT FK_stocktaking_participants_user FOREIGN KEY (user_id) REFERENCES dbo.profiles (id)
    );
END
GO

/* 038 - purchase_orders.is_urgent */
IF COL_LENGTH(N'dbo.purchase_orders', N'is_urgent') IS NULL
    ALTER TABLE dbo.purchase_orders ADD is_urgent BIT NOT NULL CONSTRAINT DF_purchase_orders_is_urgent DEFAULT 0;
GO

/* 038 - purchase_order_lines.repf_line_id (links a PO line to the Restock Form line it covers) */
IF COL_LENGTH(N'dbo.purchase_order_lines', N'repf_line_id') IS NULL
    ALTER TABLE dbo.purchase_order_lines ADD repf_line_id UNIQUEIDENTIFIER NULL
        CONSTRAINT FK_purchase_order_lines_repf_line REFERENCES dbo.replenishment_lines (id);
GO

/* 043 - supplier contact person and phone (separate fields) */
IF COL_LENGTH(N'dbo.suppliers', N'contact_person') IS NULL
    ALTER TABLE dbo.suppliers ADD contact_person NVARCHAR(200) NULL;
GO
IF COL_LENGTH(N'dbo.suppliers', N'phone_number') IS NULL
    ALTER TABLE dbo.suppliers ADD phone_number NVARCHAR(50) NULL;
GO

/* 053 - supplier email address (used by the order email queue) */
IF COL_LENGTH(N'dbo.suppliers', N'email') IS NULL
    ALTER TABLE dbo.suppliers ADD email NVARCHAR(256) NULL;
GO

/* 050 + 053 - purchase order delivery location, notes, and delivery notes */
IF COL_LENGTH(N'dbo.purchase_orders', N'delivery_location') IS NULL
    ALTER TABLE dbo.purchase_orders ADD delivery_location NVARCHAR(120) NOT NULL
        CONSTRAINT DF_purchase_orders_delivery_location DEFAULT N'Tropascape Café, Lapu-Lapu City, Cebu';
GO
IF COL_LENGTH(N'dbo.purchase_orders', N'notes') IS NULL
    ALTER TABLE dbo.purchase_orders ADD notes NVARCHAR(300) NULL;
GO
IF COL_LENGTH(N'dbo.purchase_orders', N'delivery_notes') IS NULL
    ALTER TABLE dbo.purchase_orders ADD delivery_notes NVARCHAR(300) NULL;
GO

/* 051 - Restock Form line statuses: pending, allocated, received */
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_replenishment_lines_status')
    ALTER TABLE dbo.replenishment_lines ADD CONSTRAINT CK_replenishment_lines_status
        CHECK (status IN (N'pending', N'allocated', N'received'));
GO

/* 051 - discrepancy resolution details */
IF COL_LENGTH(N'dbo.delivery_discrepancies', N'resolution_type') IS NULL
    ALTER TABLE dbo.delivery_discrepancies ADD resolution_type NVARCHAR(40) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_delivery_discrepancies_resolution')
    ALTER TABLE dbo.delivery_discrepancies ADD CONSTRAINT CK_delivery_discrepancies_resolution
        CHECK (resolution_type IS NULL OR resolution_type IN (N'credited_by_supplier', N'redelivery_needed', N'accepted_as_is', N'written_off'));
GO
IF COL_LENGTH(N'dbo.delivery_discrepancies', N'resolved_by') IS NULL
    ALTER TABLE dbo.delivery_discrepancies ADD resolved_by UNIQUEIDENTIFIER NULL
        CONSTRAINT FK_delivery_discrepancies_resolved_by REFERENCES dbo.profiles (id);
GO
IF COL_LENGTH(N'dbo.delivery_discrepancies', N'redelivery_po_id') IS NULL
    ALTER TABLE dbo.delivery_discrepancies ADD redelivery_po_id UNIQUEIDENTIFIER NULL
        CONSTRAINT FK_delivery_discrepancies_redelivery_po REFERENCES dbo.purchase_orders (id);
GO

/* 052 - delivery_correction_lines (item, batch, and quantity per correction line) */
IF OBJECT_ID(N'dbo.delivery_correction_lines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_correction_lines (
        id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_correction_lines_id DEFAULT NEWID(),
        correction_id     UNIQUEIDENTIFIER NOT NULL,
        delivery_line_id  UNIQUEIDENTIFIER NOT NULL,
        item_id           UNIQUEIDENTIFIER NOT NULL,
        batch_id          UNIQUEIDENTIFIER NULL,
        qty_base          DECIMAL(12,4)    NOT NULL,
        adjustment_id     UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_delivery_correction_lines PRIMARY KEY (id),
        CONSTRAINT CK_delivery_correction_lines_qty CHECK (qty_base > 0),
        CONSTRAINT FK_delivery_correction_lines_correction FOREIGN KEY (correction_id) REFERENCES dbo.delivery_corrections (id),
        CONSTRAINT FK_delivery_correction_lines_delivery_line FOREIGN KEY (delivery_line_id) REFERENCES dbo.delivery_lines (id),
        CONSTRAINT FK_delivery_correction_lines_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_delivery_correction_lines_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id),
        CONSTRAINT FK_delivery_correction_lines_adjustment FOREIGN KEY (adjustment_id) REFERENCES dbo.inventory_adjustments (id)
    );
END
GO

/* 053 - Restock Form completion, closed short with a note */
IF COL_LENGTH(N'dbo.replenishment_forms', N'completed_at') IS NULL
    ALTER TABLE dbo.replenishment_forms ADD completed_at DATETIMEOFFSET NULL;
GO
IF COL_LENGTH(N'dbo.replenishment_forms', N'closed_short') IS NULL
    ALTER TABLE dbo.replenishment_forms ADD closed_short BIT NOT NULL CONSTRAINT DF_replenishment_forms_closed_short DEFAULT 0;
GO
IF COL_LENGTH(N'dbo.replenishment_forms', N'closed_note') IS NULL
    ALTER TABLE dbo.replenishment_forms ADD closed_note NVARCHAR(500) NULL;
GO

/* 053 - email_outbox (order and reminder emails; sent by a separate service) */
IF OBJECT_ID(N'dbo.email_outbox', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.email_outbox (
        id          UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_email_outbox_id DEFAULT NEWID(),
        po_id       UNIQUEIDENTIFIER NULL,
        kind        NVARCHAR(20)     NOT NULL,
        to_email    NVARCHAR(256)    NOT NULL,
        subject     NVARCHAR(300)    NOT NULL,
        body        NVARCHAR(MAX)    NOT NULL,
        status      NVARCHAR(20)     NOT NULL CONSTRAINT DF_email_outbox_status DEFAULT N'pending',
        attempts    INT              NOT NULL CONSTRAINT DF_email_outbox_attempts DEFAULT 0,
        last_error  NVARCHAR(1000)   NULL,
        created_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_email_outbox_created_at DEFAULT SYSDATETIMEOFFSET(),
        sent_at     DATETIMEOFFSET   NULL,
        CONSTRAINT PK_email_outbox PRIMARY KEY (id),
        CONSTRAINT CK_email_outbox_kind CHECK (kind IN (N'order', N'reminder')),
        CONSTRAINT CK_email_outbox_status CHECK (status IN (N'pending', N'sent', N'failed')),
        CONSTRAINT FK_email_outbox_po FOREIGN KEY (po_id) REFERENCES dbo.purchase_orders (id)
    );
END
GO

/* 047 - rename later duplicate item names BEFORE the unique index, so the index never fails.
   Postgres ordered duplicates by created_at. This schema has no created_at on inventory_items,
   so the item with the smaller item_code keeps its name and the others get " (ITEMCODE)" appended. */
UPDATE i
SET i.name = i.name + N' (' + i.item_code + N')'
FROM dbo.inventory_items i
WHERE EXISTS (
    SELECT 1 FROM dbo.inventory_items o
    WHERE LOWER(LTRIM(RTRIM(o.name))) = LOWER(LTRIM(RTRIM(i.name)))
      AND o.id <> i.id
      AND o.item_code < i.item_code);
GO

/* 046 / 047 - unique names and one price per supplier, item, and day.
   If these fail, duplicate rows exist and must be fixed first (see migrations 046 and 047). */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_suppliers_name' AND object_id = OBJECT_ID(N'dbo.suppliers'))
    CREATE UNIQUE INDEX UX_suppliers_name ON dbo.suppliers (name);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_inventory_items_name' AND object_id = OBJECT_ID(N'dbo.inventory_items'))
    CREATE UNIQUE INDEX UX_inventory_items_name ON dbo.inventory_items (name);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_supplier_items_one_price_per_day' AND object_id = OBJECT_ID(N'dbo.supplier_items'))
    CREATE UNIQUE INDEX UX_supplier_items_one_price_per_day ON dbo.supplier_items (supplier_id, item_id, effective_from)
        WHERE effective_from IS NOT NULL;
GO

/* 055 - view_requisitions (read-only view of every request) */
IF NOT EXISTS (SELECT 1 FROM dbo.permissions WHERE permission_code = N'view_requisitions')
    INSERT INTO dbo.permissions (permission_code, description) VALUES (N'view_requisitions', N'See every requisition, read only');
GO

/* 043 + 055 - role links: Finance roles get review_invoice (043) and view_requisitions (055) */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM dbo.roles r
JOIN dbo.permissions p ON p.permission_code IN (N'review_invoice', N'view_requisitions')
WHERE r.role_code IN (N'finance_manager', N'assistant_finance_manager', N'ceo')
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO

/* ===========================================================================
   MIGRATIONS 057 TO 076 (tables, columns, checks, indexes, seed links)
   Business logic from Postgres functions and triggers is NOT in this file.
   Supabase storage buckets and pg_cron jobs are NOT translated (see save-state).
   =========================================================================== */

/* 059 - disposal_requests (a disposal is requested first; stock changes only when approved) */
IF OBJECT_ID(N'dbo.disposal_requests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.disposal_requests (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_disposal_requests_id DEFAULT NEWID(),
        item_id         UNIQUEIDENTIFIER NOT NULL,
        batch_id        UNIQUEIDENTIFIER NOT NULL,
        qty_base        DECIMAL(12,4)    NOT NULL,
        reason          NVARCHAR(500)    NOT NULL,
        evidence_ref    NVARCHAR(500)    NULL,
        status          NVARCHAR(20)     NOT NULL CONSTRAINT DF_disposal_requests_status DEFAULT N'pending',
        requested_by    UNIQUEIDENTIFIER NOT NULL,
        requested_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_disposal_requests_requested_at DEFAULT SYSDATETIMEOFFSET(),
        decided_by      UNIQUEIDENTIFIER NULL,
        decided_at      DATETIMEOFFSET   NULL,
        decision_note   NVARCHAR(500)    NULL,
        disposal_id     UNIQUEIDENTIFIER NULL,
        CONSTRAINT PK_disposal_requests PRIMARY KEY (id),
        CONSTRAINT CK_disposal_requests_qty CHECK (qty_base > 0),
        CONSTRAINT CK_disposal_requests_status CHECK (status IN (N'pending', N'approved', N'rejected')),
        CONSTRAINT FK_disposal_requests_item FOREIGN KEY (item_id) REFERENCES dbo.inventory_items (id),
        CONSTRAINT FK_disposal_requests_batch FOREIGN KEY (batch_id) REFERENCES dbo.inventory_batches (id),
        CONSTRAINT FK_disposal_requests_requested_by FOREIGN KEY (requested_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_disposal_requests_decided_by FOREIGN KEY (decided_by) REFERENCES dbo.profiles (id),
        CONSTRAINT FK_disposal_requests_disposal FOREIGN KEY (disposal_id) REFERENCES dbo.disposals (id)
    );
END
GO

/* 059 / 060 - inventory_adjustments.adjustment_type (set from the reason text; delivery corrections and write-offs) */
IF COL_LENGTH(N'dbo.inventory_adjustments', N'adjustment_type') IS NULL
    ALTER TABLE dbo.inventory_adjustments ADD adjustment_type NVARCHAR(30) NOT NULL
        CONSTRAINT DF_inventory_adjustments_type DEFAULT N'manual_adjustment';
GO
/* Scoped to the parent table: a name-only check can match a constraint on another table and fail with error 3728. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inventory_adjustments_type' AND parent_object_id = OBJECT_ID(N'dbo.inventory_adjustments'))
    ALTER TABLE dbo.inventory_adjustments DROP CONSTRAINT CK_inventory_adjustments_type;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inventory_adjustments_type' AND parent_object_id = OBJECT_ID(N'dbo.inventory_adjustments'))
    ALTER TABLE dbo.inventory_adjustments ADD CONSTRAINT CK_inventory_adjustments_type
        CHECK (adjustment_type IN (N'manual_adjustment', N'delivery_correction', N'written_off', N'stock_count'));
GO
UPDATE dbo.inventory_adjustments SET adjustment_type = N'delivery_correction'
WHERE reason LIKE N'Delivery correction:%' AND adjustment_type = N'manual_adjustment';
GO
UPDATE dbo.inventory_adjustments SET adjustment_type = N'written_off'
WHERE reason LIKE N'Written off after discrepancy:%' AND adjustment_type = N'manual_adjustment';
GO

/* 33c - approval note for stock adjustments (the web app saves it: AdjustmentApprovals.js approveAdjustment note) */
IF COL_LENGTH(N'dbo.inventory_adjustments', N'decision_note') IS NULL
    ALTER TABLE dbo.inventory_adjustments ADD decision_note NVARCHAR(500) NULL;
GO

/* 063 - unique batch numbers across the whole table (automatic ITEMCODE-YYYYMMDD-001 format) */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_inventory_batches_number' AND object_id = OBJECT_ID(N'dbo.inventory_batches'))
    CREATE UNIQUE INDEX UX_inventory_batches_number ON dbo.inventory_batches (batch_number);
GO

/* 064 - order details change: new change type and proposed values */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_po_change_requests_type' AND parent_object_id = OBJECT_ID(N'dbo.purchase_order_change_requests'))
    ALTER TABLE dbo.purchase_order_change_requests DROP CONSTRAINT CK_po_change_requests_type;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_po_change_requests_type' AND parent_object_id = OBJECT_ID(N'dbo.purchase_order_change_requests'))
    ALTER TABLE dbo.purchase_order_change_requests ADD CONSTRAINT CK_po_change_requests_type
        CHECK (change_type IN (N'amendment', N'cancellation', N'details'));
GO
IF COL_LENGTH(N'dbo.purchase_order_change_requests', N'proposed_expected') IS NULL
    ALTER TABLE dbo.purchase_order_change_requests ADD proposed_expected DATE NULL;
GO
IF COL_LENGTH(N'dbo.purchase_order_change_requests', N'proposed_location') IS NULL
    ALTER TABLE dbo.purchase_order_change_requests ADD proposed_location NVARCHAR(120) NULL;
GO
IF COL_LENGTH(N'dbo.purchase_order_change_requests', N'proposed_notes') IS NULL
    ALTER TABLE dbo.purchase_order_change_requests ADD proposed_notes NVARCHAR(300) NULL;
GO

/* 071 - a Restock Form item can be cancelled */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_replenishment_lines_status' AND parent_object_id = OBJECT_ID(N'dbo.replenishment_lines'))
    ALTER TABLE dbo.replenishment_lines DROP CONSTRAINT CK_replenishment_lines_status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_replenishment_lines_status' AND parent_object_id = OBJECT_ID(N'dbo.replenishment_lines'))
    ALTER TABLE dbo.replenishment_lines ADD CONSTRAINT CK_replenishment_lines_status
        CHECK (status IN (N'pending', N'allocated', N'received', N'cancelled'));
GO

/* 072 - receipt photos for every delivery (file bytes stay in the file store, not SQL) */
IF OBJECT_ID(N'dbo.delivery_receipt_photos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.delivery_receipt_photos (
        id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_delivery_receipt_photos_id DEFAULT NEWID(),
        delivery_id  UNIQUEIDENTIFIER NOT NULL,
        file_path    NVARCHAR(500)    NOT NULL,
        uploaded_by  UNIQUEIDENTIFIER NOT NULL,
        uploaded_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_delivery_receipt_photos_uploaded_at DEFAULT SYSDATETIMEOFFSET(),
        sent_at      DATETIMEOFFSET   NULL,
        CONSTRAINT PK_delivery_receipt_photos PRIMARY KEY (id),
        CONSTRAINT FK_delivery_receipt_photos_delivery FOREIGN KEY (delivery_id) REFERENCES dbo.deliveries (id),
        CONSTRAINT FK_delivery_receipt_photos_uploaded_by FOREIGN KEY (uploaded_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 072 (desktop) - receipt photo bytes stored in SQL Server, as the desktop equivalent of the web's Supabase Storage.
   Idempotent. file_path stays NOT NULL and holds a label only for new photos. Photos still on disk are moved
   into photo_bytes once by DatabaseBootstrapper. */
IF COL_LENGTH(N'dbo.delivery_receipt_photos', N'photo_bytes') IS NULL
    ALTER TABLE dbo.delivery_receipt_photos ADD photo_bytes VARBINARY(MAX) NULL;
GO

/* 075 - requisition IS/AR (issue slip and acknowledgement receipt), one per request */
IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'requisition_isar_code_seq' AND schema_id = SCHEMA_ID(N'dbo'))
    CREATE SEQUENCE dbo.requisition_isar_code_seq AS INT START WITH 1 INCREMENT BY 1;
GO
IF OBJECT_ID(N'dbo.requisition_isars', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_isars (
        id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_requisition_isars_id DEFAULT NEWID(),
        isar_code       NVARCHAR(50)     NOT NULL,
        requisition_id  UNIQUEIDENTIFIER NOT NULL,
        signed_by       UNIQUEIDENTIFIER NOT NULL,
        signed_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisition_isars_signed_at DEFAULT SYSDATETIMEOFFSET(),
        created_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_requisition_isars_created_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT PK_requisition_isars PRIMARY KEY (id),
        CONSTRAINT UQ_requisition_isars_code UNIQUE (isar_code),
        CONSTRAINT UQ_requisition_isars_requisition UNIQUE (requisition_id),
        CONSTRAINT FK_requisition_isars_requisition FOREIGN KEY (requisition_id) REFERENCES dbo.requisitions (id),
        CONSTRAINT FK_requisition_isars_signed_by FOREIGN KEY (signed_by) REFERENCES dbo.profiles (id)
    );
END
GO

/* 058 / 064 / 072 / 075 - email_outbox: status and kind values, delivery and IS/AR links */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_email_outbox_status' AND parent_object_id = OBJECT_ID(N'dbo.email_outbox'))
    ALTER TABLE dbo.email_outbox DROP CONSTRAINT CK_email_outbox_status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_email_outbox_status' AND parent_object_id = OBJECT_ID(N'dbo.email_outbox'))
    ALTER TABLE dbo.email_outbox ADD CONSTRAINT CK_email_outbox_status
        CHECK (status IN (N'pending', N'sending', N'sent', N'failed'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_email_outbox_kind' AND parent_object_id = OBJECT_ID(N'dbo.email_outbox'))
    ALTER TABLE dbo.email_outbox DROP CONSTRAINT CK_email_outbox_kind;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_email_outbox_kind' AND parent_object_id = OBJECT_ID(N'dbo.email_outbox'))
    ALTER TABLE dbo.email_outbox ADD CONSTRAINT CK_email_outbox_kind
        CHECK (kind IN (N'order', N'reminder', N'update', N'finalize', N'requisition_isar'));
GO
IF COL_LENGTH(N'dbo.email_outbox', N'delivery_id') IS NULL
    ALTER TABLE dbo.email_outbox ADD delivery_id UNIQUEIDENTIFIER NULL
        CONSTRAINT FK_email_outbox_delivery REFERENCES dbo.deliveries (id);
GO
IF COL_LENGTH(N'dbo.email_outbox', N'requisition_isar_id') IS NULL
    ALTER TABLE dbo.email_outbox ADD requisition_isar_id UNIQUEIDENTIFIER NULL
        CONSTRAINT FK_email_outbox_requisition_isar REFERENCES dbo.requisition_isars (id);
GO

/* 070 - every active role can receive deliveries (receive_delivery, adds only) */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM dbo.roles r
CROSS JOIN dbo.permissions p
WHERE p.permission_code = N'receive_delivery'
  AND r.active = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO

/* Units of measure (reference data). The web app filled this table by hand; it must be seeded here so the
   Unit dropdown is never empty. Idempotent: inserts only the codes that are missing, so an existing database
   gets them on the next start. Units seen in the web screenshots: L, pack. Others from migration 002: kg, g, mL, box, piece. */
INSERT INTO dbo.units_of_measure (unit_code, display_name, dimension)
SELECT v.unit_code, v.display_name, v.dimension
FROM (VALUES
    (N'kg',    N'Kilogram',   N'weight'),
    (N'g',     N'Gram',       N'weight'),
    (N'L',     N'Liter',      N'volume'),
    (N'mL',    N'Milliliter', N'volume'),
    (N'pack',  N'Pack',       N'count'),
    (N'box',   N'Box',        N'count'),
    (N'piece', N'Piece',      N'count')
) AS v (unit_code, display_name, dimension)
WHERE NOT EXISTS (SELECT 1 FROM dbo.units_of_measure u WHERE u.unit_code = v.unit_code);
GO

/* CEO keeps ALL permissions (re-applied so codes added above are included) */
INSERT INTO dbo.role_permissions (role_id, permission_id)
SELECT r.id, p.id
FROM dbo.roles r
CROSS JOIN dbo.permissions p
WHERE r.role_code = N'ceo'
  AND NOT EXISTS (SELECT 1 FROM dbo.role_permissions rp WHERE rp.role_id = r.id AND rp.permission_id = p.id);
GO
