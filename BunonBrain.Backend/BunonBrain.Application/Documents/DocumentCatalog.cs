using BunonBrain.Application.Access;

namespace BunonBrain.Application.Documents;

public static class DocumentStatuses
{
    public const string Draft = "DRAFT";
    public const string Submitted = "SUBMITTED";
    public const string UnderReview = "UNDER_REVIEW";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Archived = "ARCHIVED";
    public static readonly string[] All = { Draft, Submitted, UnderReview, Approved, Rejected, Archived };
    /// <summary>Waiting for a reviewer or approver.</summary>
    public static readonly string[] Pending = { Submitted, UnderReview };
    /// <summary>Content can be edited (by a preparer).</summary>
    public static bool Editable(string s) => s is Draft or Rejected;
}

public static class ApprovalLevels
{
    /// <summary>Filed on submission; no approver (low-risk records and system reports).</summary>
    public const string None = "NONE";
    /// <summary>One approver (not the preparer).</summary>
    public const string Single = "SINGLE";
    /// <summary>Verified by a reviewer, then approved by a different person.</summary>
    public const string ReviewAndApprove = "REVIEW_AND_APPROVE";
    public static readonly string[] All = { None, Single, ReviewAndApprove };
}

public static class DocumentRisks
{
    public const string Low = "LOW";
    public const string Normal = "NORMAL";
    /// <summary>Financial, compliance and shipment documents: approval needs <c>documents.approve_high</c>.</summary>
    public const string High = "HIGH";
}

public static class DocumentSources
{
    public const string Form = "FORM";
    public const string Generated = "GENERATED";
    public const string Upload = "UPLOAD";
    public const string Template = "TEMPLATE";
}

/// <summary>Document categories (departments) and the permission that opens each.</summary>
public static class DocumentCategories
{
    public const string Production = "production";
    public const string Hr = "hr";
    public const string Store = "store";
    public const string Quality = "quality";
    public const string Merchandising = "merchandising";
    public const string Compliance = "compliance";
    public const string Commercial = "commercial";
    public const string Devices = "devices";
    public const string Procurement = "procurement";
    public const string Accounts = "accounts";
    public const string Maintenance = "maintenance";
    public const string Security = "security";

    public static readonly IReadOnlyList<(string Code, string Name, string Permission, string Prefix)> All = new[]
    {
        (Production, "Production", Permissions.DocCatProduction, "PRD"),
        (Hr, "HR & attendance", Permissions.DocCatHr, "HR"),
        (Store, "Store & inventory", Permissions.DocCatStore, "STR"),
        (Quality, "Quality", Permissions.DocCatQuality, "QC"),
        (Merchandising, "Merchandising", Permissions.DocCatMerchandising, "MER"),
        (Compliance, "Compliance", Permissions.DocCatCompliance, "CMP"),
        (Commercial, "Commercial & shipping", Permissions.DocCatCommercial, "COM"),
        (Devices, "Devices", Permissions.DocCatDevices, "DEV"),
        (Procurement, "Procurement", Permissions.DocCatProcurement, "PUR"),
        (Accounts, "Accounts & finance", Permissions.DocCatAccounts, "ACC"),
        (Maintenance, "Maintenance", Permissions.DocCatMaintenance, "MNT"),
        (Security, "Security & gate", Permissions.DocCatSecurity, "SEC"),
    };

    public static string? PermissionFor(string category) => All.FirstOrDefault(c => c.Code == category).Permission;

    public static string PrefixFor(string category) => All.FirstOrDefault(c => c.Code == category).Prefix ?? "DOC";

    /// <summary>The categories a caller can work in: every one with <c>documents.control</c>, else those whose permission they hold.</summary>
    public static IReadOnlyList<string> For(AccessContext c) =>
        All.Where(x => c.Has(Permissions.DocumentsControl) || c.Has(x.Permission)).Select(x => x.Code).ToArray();
}

public enum FieldKind { Text, TextArea, Number, Integer, Date, Select, Boolean, Table }

/// <summary>One field of a document type (or one column of a table field).</summary>
/// <param name="Computed">Calculated by the server (totals, AQL, balances) or filled from records; never typed by a person.</param>
/// <param name="Lookup">Auto-fill from records: <c>item</c> (store item code), <c>worker</c> (Worker ID), <c>merch_order</c> (buyer PO), <c>machine</c> (asset tag), <c>document</c> (a document reference).</param>
public sealed record FieldDef(
    string Key, string Label, FieldKind Kind, bool Required = false, IReadOnlyList<string>? Options = null,
    IReadOnlyList<FieldDef>? Columns = null, bool Computed = false, string? Help = null, string? Unit = null, string? Lookup = null);

public enum PeriodKind { None, Day, Range }

/// <summary>A document type: what it holds, how it is made and how it is approved by default.</summary>
public sealed record DocumentTypeDef(
    string Code,
    string Name,
    string Category,
    string Description,
    string Risk,
    string DefaultApproval,
    PeriodKind Period,
    /// <summary>Generated from operational records (deterministic); people add remarks, they don't retype figures.</summary>
    bool Generated,
    IReadOnlyList<FieldDef> Fields,
    /// <summary>The document can be about one production line (line-scoped access applies).</summary>
    bool LineOption = false,
    bool DefaultAutoGenerate = false,
    bool DefaultExpectedDaily = false,
    /// <summary>Field whose value identifies the document (invoice no., challan no. …) for duplicate prevention; otherwise the period is used.</summary>
    string? NumberField = null,
    /// <summary>Generation parameters (e.g. item category of a stock register).</summary>
    IReadOnlyList<FieldDef>? Parameters = null,
    /// <summary>Words that point at this type (deterministic classification of uploads).</summary>
    IReadOnlyList<string>? Keywords = null);

/// <summary>
/// Every document type BunonBrain automates, grouped by department. This is
/// the single definition the API, validation, generation, rendering, AI
/// extraction (field schemas) and the frontend's generic forms use; a new
/// type is a new entry here (plus a generator or calculator when it needs one).
/// </summary>
public static class DocumentCatalog
{
    private static FieldDef T(string k, string l, bool req = false, string? help = null, string? lookup = null) => new(k, l, FieldKind.Text, req, Help: help, Lookup: lookup);
    private static FieldDef A(string k, string l, bool req = false, string? help = null) => new(k, l, FieldKind.TextArea, req, Help: help);
    private static FieldDef N(string k, string l, bool req = false, string? unit = null) => new(k, l, FieldKind.Number, req, Unit: unit);
    private static FieldDef I(string k, string l, bool req = false, string? unit = null) => new(k, l, FieldKind.Integer, req, Unit: unit);
    private static FieldDef D(string k, string l, bool req = false) => new(k, l, FieldKind.Date, req);
    private static FieldDef S(string k, string l, bool req, params string[] options) => new(k, l, FieldKind.Select, req, options);
    private static FieldDef B(string k, string l) => new(k, l, FieldKind.Boolean);
    private static FieldDef C(string k, string l, FieldKind kind = FieldKind.Number, string? unit = null) => new(k, l, kind, Computed: true, Unit: unit);
    private static FieldDef CT(string k, string l) => new(k, l, FieldKind.Text, Computed: true);
    private static FieldDef Tbl(string k, string l, bool req, params FieldDef[] cols) => new(k, l, FieldKind.Table, req, Columns: cols);
    /// <summary>A table filled from records (read-only).</summary>
    private static FieldDef GTbl(string k, string l, params FieldDef[] cols) => new(k, l, FieldKind.Table, Columns: cols, Computed: true);

    private static readonly FieldDef Remarks = A("remarks", "Remarks");

    private static readonly string[] StageColumns = { "cutting", "sewingInput", "sewingOutput", "finishing", "packing" };

    public static readonly IReadOnlyList<DocumentTypeDef> All = new DocumentTypeDef[]
    {
        // ── Production ──────────────────────────────────────────────────────
        new("production.daily", "Daily Production Report", DocumentCategories.Production,
            "Factory output of one day by line and stage, with rework, rejects and downtime, from the recorded production output.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, DefaultAutoGenerate: true, DefaultExpectedDaily: true,
            Keywords: new[] { "daily production", "production report", "output" },
            Fields: new[]
            {
                C("cutting", "Cut (pcs)", FieldKind.Integer), C("sewingInput", "Sewing input (pcs)", FieldKind.Integer), C("sewingOutput", "Sewing output (pcs)", FieldKind.Integer),
                C("finishing", "Finished (pcs)", FieldKind.Integer), C("packing", "Packed (pcs)", FieldKind.Integer),
                C("rework", "Rework (pcs)", FieldKind.Integer), C("reject", "Rejected (pcs)", FieldKind.Integer), C("downtimeMinutes", "Downtime (min)", unit: "min"),
                GTbl("lines", "Output by line", CT("line", "Line"), C("cutting", "Cut", FieldKind.Integer), C("sewingInput", "Sew in", FieldKind.Integer),
                    C("sewingOutput", "Sew out", FieldKind.Integer), C("finishing", "Finished", FieldKind.Integer), C("packing", "Packed", FieldKind.Integer),
                    C("rework", "Rework", FieldKind.Integer), C("reject", "Reject", FieldKind.Integer), C("operators", "Operators (avg)"), C("downtimeMinutes", "Downtime min")),
                Remarks,
            }),
        new("production.line", "Line-wise Production Report", DocumentCategories.Production,
            "One line's output of one day by order and stage.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, LineOption: true,
            Keywords: new[] { "line wise", "line-wise", "line report", "hourly" },
            Fields: new[]
            {
                C("total", "Good pieces", FieldKind.Integer), C("rework", "Rework", FieldKind.Integer), C("reject", "Reject", FieldKind.Integer), C("downtimeMinutes", "Downtime (min)"),
                GTbl("rows", "Output by order and stage", CT("order", "Order"), CT("buyer", "Buyer"), CT("stage", "Stage"), C("quantity", "Good", FieldKind.Integer),
                    C("rework", "Rework", FieldKind.Integer), C("reject", "Reject", FieldKind.Integer), C("operators", "Operators (avg)")),
                Remarks,
            }),
        Stage("production.cutting", "Cutting Report", "Pieces cut per line and order.", new[] { "cutting" }, new[] { "cutting", "cut report", "lay" }),
        Stage("production.sewing", "Sewing Report", "Sewing input and output per line and order.", new[] { "sewingInput", "sewingOutput" }, new[] { "sewing", "sewing output", "sewing input" }),
        Stage("production.finishing", "Finishing Report", "Finished and packed pieces per line and order.", new[] { "finishing", "packing" }, new[] { "finishing", "packing report", "iron" }),
        new("production.wip", "WIP Report", DocumentCategories.Production,
            "Work in progress per open order up to a date: cut not yet in sewing, in sewing, sewn but not finished.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true, LineOption: true,
            Keywords: new[] { "wip", "work in progress" },
            Fields: new[]
            {
                C("cuttingWip", "Cutting WIP (pcs)", FieldKind.Integer), C("sewingWip", "Sewing WIP (pcs)", FieldKind.Integer), C("finishingWip", "Finishing WIP (pcs)", FieldKind.Integer),
                GTbl("orders", "WIP by order", CT("order", "Order"), CT("buyer", "Buyer"), C("orderQty", "Order qty", FieldKind.Integer), C("cut", "Cut", FieldKind.Integer),
                    C("sewingInput", "Sew in", FieldKind.Integer), C("sewingOutput", "Sew out", FieldKind.Integer), C("finishing", "Finished", FieldKind.Integer),
                    C("cuttingWip", "Cut WIP", FieldKind.Integer), C("sewingWip", "Sew WIP", FieldKind.Integer), C("finishingWip", "Finish WIP", FieldKind.Integer)),
                Remarks,
            }),
        new("production.downtime", "Downtime Report", DocumentCategories.Production,
            "Line downtime recorded with output and machine stoppages (stopped, error, maintenance, offline) of one day.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, LineOption: true,
            Keywords: new[] { "downtime", "breakdown", "stoppage" },
            Fields: new[]
            {
                C("lineDowntimeMinutes", "Recorded line downtime (min)"), C("machineDowntimeMinutes", "Machine stoppage (min)"),
                GTbl("lineDowntime", "Line downtime", CT("line", "Line"), CT("order", "Order"), CT("from", "From"), CT("to", "To"), C("minutes", "Minutes"), CT("reason", "Reason")),
                GTbl("machineDowntime", "Machine stoppages", CT("machine", "Machine"), CT("line", "Line"), CT("state", "State"), CT("from", "From"), CT("to", "To"), C("minutes", "Minutes"), CT("reason", "Reason")),
                Remarks,
            }),

        // ── HR ──────────────────────────────────────────────────────────────
        new("hr.attendance", "Attendance Report", DocumentCategories.Hr,
            "Attendance of one day from the attendance sessions (RFID, manual punches): present, late, early departure, missing punches, approved leave and absent scheduled workers. Holidays have no absence.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, DefaultAutoGenerate: true, DefaultExpectedDaily: true, LineOption: true,
            Keywords: new[] { "attendance", "present", "in time", "out time" },
            Fields: new[]
            {
                C("scheduled", "Scheduled", FieldKind.Integer), C("present", "Present", FieldKind.Integer), C("absent", "Absent", FieldKind.Integer),
                C("onLeave", "On approved leave", FieldKind.Integer), CT("holiday", "Holiday"), C("late", "Late", FieldKind.Integer),
                C("earlyDeparture", "Early departure", FieldKind.Integer), C("missingPunch", "Missing punch", FieldKind.Integer), C("netHours", "Net working hours", unit: "h"),
                GTbl("rows", "Workers", CT("workerCode", "Worker ID"), CT("name", "Name"), CT("line", "Line"), CT("checkIn", "In"), CT("checkOut", "Out"),
                    C("netMinutes", "Net min", FieldKind.Integer), C("lateMinutes", "Late min", FieldKind.Integer), CT("status", "Status")),
                Remarks,
            }),
        new("hr.late_absent", "Late / Absent Report", DocumentCategories.Hr,
            "Workers who were late, left early, missed a punch or were absent although scheduled, on one day (approved leave and holidays are not absence).",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, LineOption: true,
            Keywords: new[] { "late", "absent", "absence" },
            Fields: new[]
            {
                C("late", "Late", FieldKind.Integer), C("absent", "Absent", FieldKind.Integer), C("onLeave", "On approved leave", FieldKind.Integer),
                C("earlyDeparture", "Early departure", FieldKind.Integer), C("missingPunch", "Missing punch", FieldKind.Integer),
                GTbl("rows", "Exceptions", CT("workerCode", "Worker ID"), CT("name", "Name"), CT("line", "Line"), CT("kind", "Kind"), C("minutes", "Minutes", FieldKind.Integer)),
                Remarks,
            }),
        new("hr.overtime", "Overtime Report", DocumentCategories.Hr,
            "Overtime requested, approved, worked (from attendance) and confirmed payable in a period.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Range, Generated: true, LineOption: true,
            Keywords: new[] { "overtime", "ot sheet", "extra hours" },
            Fields: new[]
            {
                C("requestedMinutes", "Requested (min)", FieldKind.Integer), C("approvedMinutes", "Approved (min)", FieldKind.Integer),
                C("actualMinutes", "Worked (min)", FieldKind.Integer), C("payableMinutes", "Payable, confirmed (min)", FieldKind.Integer), C("unconfirmed", "Not yet confirmed", FieldKind.Integer),
                GTbl("rows", "Overtime", CT("workerCode", "Worker ID"), CT("name", "Name"), CT("date", "Date"), C("requested", "Requested", FieldKind.Integer),
                    C("approved", "Approved", FieldKind.Integer), C("actual", "Worked", FieldKind.Integer), C("payable", "Payable", FieldKind.Integer), CT("status", "Status")),
                Remarks,
            }),
        new("hr.leave", "Leave Record", DocumentCategories.Hr,
            "A worker's leave: type, dates and reason. Days are counted by the server.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "leave", "sick leave", "casual leave", "annual leave", "maternity" },
            Fields: new[]
            {
                T("workerCode", "Worker ID", true, lookup: "worker"), CT("workerName", "Worker name"), CT("line", "Line"),
                S("leaveType", "Leave type", true, "CASUAL", "SICK", "ANNUAL", "MATERNITY", "UNPAID", "OTHER"),
                D("fromDate", "From", true), D("toDate", "To", true), C("days", "Days", FieldKind.Integer), A("reason", "Reason", true), Remarks,
            }),
        new("hr.employee", "Employee Information", DocumentCategories.Hr,
            "Employment record of one worker, filled from the worker directory (no personal contact details).",
            DocumentRisks.Low, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "workerCode",
            Keywords: new[] { "employee information", "personal file", "employee record", "joining" },
            Fields: new[]
            {
                T("workerCode", "Worker ID", true, lookup: "worker"), CT("fullName", "Full name"), CT("employeeCode", "Employee no."), CT("designation", "Designation"),
                CT("grade", "Grade"), CT("department", "Department"), CT("line", "Line"), CT("joinedOn", "Joined on"), CT("employmentType", "Employment type"), CT("status", "Status"),
                Remarks,
            }),
        new("hr.appointment_letter", "Appointment Letter", DocumentCategories.Hr,
            "A worker's appointment letter, filled from the worker directory: designation, grade, joining date, probation and the wage break-up (basic, house rent, medical, conveyance, food; gross calculated). A gross below the garment-sector minimum wage or a house rent under half of the basic is flagged.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "letterNo",
            Keywords: new[] { "appointment letter", "letter of appointment", "joining letter", "offer letter" },
            Fields: new[]
            {
                T("letterNo", "Letter no.", true), T("workerCode", "Worker ID", true, lookup: "worker"), CT("fullName", "Name"), CT("designation", "Designation"),
                CT("grade", "Grade"), CT("department", "Department"), CT("joinedOn", "Joining date"), D("issueDate", "Issued on", true), I("probationMonths", "Probation (months)"),
                N("basic", "Basic", true), N("houseRent", "House rent", true), N("medical", "Medical"), N("conveyance", "Conveyance"), N("food", "Food"), C("gross", "Gross wage"),
                T("workingHours", "Working hours"), A("terms", "Other terms"), Remarks,
            }),
        new("hr.id_card", "Worker ID Card", DocumentCategories.Hr,
            "An identity card issued to a worker, filled from the worker directory (name, designation, department, joining date). A second live card for the same worker, or a card for a worker who is not active, is flagged.",
            DocumentRisks.Low, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "cardNo",
            Keywords: new[] { "id card", "identity card", "worker card" },
            Fields: new[]
            {
                T("cardNo", "Card no.", true), T("workerCode", "Worker ID", true, lookup: "worker"), CT("fullName", "Name"), CT("designation", "Designation"),
                CT("department", "Department"), CT("joinedOn", "Joining date"), D("issueDate", "Issued on", true), D("validUntil", "Valid until"),
                S("bloodGroup", "Blood group", false, "A+", "A-", "B+", "B-", "O+", "O-", "AB+", "AB-"), Remarks,
            }),
        new("hr.service_book", "Service Book", DocumentCategories.Hr,
            "A worker's service book (one per worker): personal particulars, nominee and the wage history, with the employment details from the worker directory. The age at joining is checked (under 14 refused, under 18 flagged) and the date of birth against the directory.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "workerCode",
            Keywords: new[] { "service book", "service record", "service history" },
            Fields: new[]
            {
                T("workerCode", "Worker ID", true, lookup: "worker"), CT("fullName", "Name"), CT("designation", "Designation"), CT("department", "Department"), CT("joinedOn", "Joining date"),
                T("fatherName", "Father's name", true), T("motherName", "Mother's name", true), D("dateOfBirth", "Date of birth", true), T("nidNo", "NID / birth registration no."),
                A("permanentAddress", "Permanent address", true), A("presentAddress", "Present address"), T("nominee", "Nominee"), T("nomineeRelation", "Nominee's relation"),
                Tbl("wageHistory", "Wage history", false, D("effectiveFrom", "From", true), T("designation", "Designation"), N("basic", "Basic", true), N("gross", "Gross", true), T("reason", "Reason")),
                Remarks,
            }),
        new("hr.payroll_input", "Payroll Input Report", DocumentCategories.Hr,
            "Per-worker days present, on approved leave and absent, net hours, late count and confirmed payable overtime for a pay period. Input for payroll; no salary is calculated.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.Range, Generated: true,
            Keywords: new[] { "payroll", "salary input", "wage" },
            Fields: new[]
            {
                C("workers", "Workers", FieldKind.Integer), C("presentDays", "Present days (total)", FieldKind.Integer), C("leaveDays", "Approved leave days (total)", FieldKind.Integer),
                C("absentDays", "Absent days (total)", FieldKind.Integer), C("holidays", "Holidays in the period", FieldKind.Integer), C("netHours", "Net hours (total)", unit: "h"),
                C("payableOtMinutes", "Payable OT (min)", FieldKind.Integer), C("unconfirmedOt", "OT not yet confirmed", FieldKind.Integer),
                GTbl("rows", "Workers", CT("workerCode", "Worker ID"), CT("name", "Name"), C("presentDays", "Present days", FieldKind.Integer),
                    C("leaveDays", "Leave days", FieldKind.Integer), C("absentDays", "Absent days", FieldKind.Integer), C("netHours", "Net hours"),
                    C("lateCount", "Late", FieldKind.Integer), C("payableOtMinutes", "Payable OT min", FieldKind.Integer), C("unconfirmedOt", "OT unconfirmed", FieldKind.Integer)),
                Remarks,
            }),

        // ── Store ───────────────────────────────────────────────────────────
        new("store.grn", "Goods Receive Note (GRN)", DocumentCategories.Store,
            "Materials received from a supplier. When approved, accepted quantities are added to stock (new item codes are created); fabric listed roll by roll becomes roll stock.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "challanNo",
            Keywords: new[] { "goods receive", "goods received", "grn", "delivery challan", "challan" },
            Fields: new[]
            {
                T("supplier", "Supplier", true, lookup: "supplier"), T("challanNo", "Challan / delivery no.", true), T("poReference", "PO reference"), D("receivedOn", "Received on", true),
                Tbl("items", "Items", true, T("itemCode", "Item code", true, lookup: "item"), T("itemName", "Item name", true),
                    S("category", "Category", false, "FABRIC", "ACCESSORIES", "TRIMS", "PACKING", "CHEMICALS", "OTHER"), T("unit", "Unit", true),
                    N("orderedQty", "Ordered"), N("receivedQty", "Received", true), N("acceptedQty", "Accepted", true), N("rejectedQty", "Rejected"),
                    N("unitCost", "Unit cost"), C("amount", "Amount")),
                Tbl("rolls", "Fabric rolls (roll-wise receipt)", false, T("itemCode", "Item code", true, lookup: "item"), T("rollNumber", "Roll no.", true),
                    T("lotNumber", "Lot / dye lot"), T("color", "Colour"), T("shadeGroup", "Shade"), N("widthCm", "Width (cm)"), N("quantity", "Quantity", true),
                    T("warehouse", "Warehouse"), T("location", "Rack / bin")),
                C("totalAccepted", "Total accepted"), C("totalAmount", "Total amount"), C("rollCount", "Rolls", FieldKind.Integer), Remarks,
            }),
        new("store.gate_pass", "Gate Pass", DocumentCategories.Store,
            "Goods leaving or entering through the factory gate, authorised before they move: returnable items need a return date and their returns are tracked. Security checks the goods against the approved pass in the gate movement log.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "passNo",
            Keywords: new[] { "gate pass", "out pass", "returnable", "non-returnable", "gate out", "gate in" },
            Fields: new[]
            {
                T("passNo", "Gate pass no.", true), D("passDate", "Date", true), S("direction", "Direction", true, "OUT", "IN"),
                S("passType", "Type", true, "RETURNABLE", "NON_RETURNABLE"), T("party", "To / from (party)", true), A("purpose", "Purpose", true),
                T("referenceDocument", "Reference (challan, issue note, GRN, PO)"), T("vehicleNo", "Vehicle no."), T("driverName", "Driver / carrier"),
                D("expectedReturnDate", "Expected back by"),
                Tbl("items", "Items", true, T("itemCode", "Item code", lookup: "item"), T("description", "Description", true), T("unit", "Unit", true),
                    N("quantity", "Quantity", true), N("returnedQty", "Returned")),
                C("totalQuantity", "Total quantity"), C("outstanding", "Still to come back"),
                B("checkedAtGate", "Checked at the gate"), T("checkedBy", "Checked by (security)"), Remarks,
            }),
        new("store.gate_register", "Gate Register", DocumentCategories.Store,
            "The gate passes of a day and every returnable item still out on that day (from the approved gate passes), with the ones past their return date.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "gate register", "gate book", "returnable register" },
            Fields: new[]
            {
                C("passesToday", "Passes that day", FieldKind.Integer), C("returnablesOut", "Returnable passes out", FieldKind.Integer), C("overdue", "Overdue returns", FieldKind.Integer),
                GTbl("rows", "Gate passes", CT("passNo", "Pass"), CT("passDate", "Date"), CT("direction", "In / out"), CT("passType", "Type"), CT("party", "Party"),
                    CT("purpose", "Purpose"), C("quantity", "Quantity"), C("outstanding", "Still out"), CT("expectedReturnDate", "Back by"), CT("status", "Status"), CT("gateChecked", "At the gate"), CT("document", "Document")),
                Remarks,
            }),
        new("store.requisition", "Material Requisition", DocumentCategories.Store,
            "A department's or line's request for materials from the store.",
            DocumentRisks.Low, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "requisition", "material request", "indent" },
            Fields: new[]
            {
                T("department", "Requesting department / line", true), T("orderReference", "Order / style"), D("requiredBy", "Required by", true),
                Tbl("items", "Items", true, T("itemCode", "Item code", true, lookup: "item"), CT("itemName", "Item name"), CT("unit", "Unit"),
                    N("quantity", "Quantity", true), C("balance", "Store balance"), T("purpose", "Purpose")),
                Remarks,
            }),
        new("store.issue", "Material Issue Note", DocumentCategories.Store,
            "Materials issued from the store. When approved, quantities leave stock (and the rolls listed); issuing more than the item or roll balance is refused.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "material issue", "issue note", "issue slip", "store issue" },
            Fields: new[]
            {
                T("requisitionReference", "Requisition (document reference)", lookup: "document"), T("issuedTo", "Issued to (department / line)", true), D("issuedOn", "Issued on", true),
                Tbl("items", "Items", true, T("itemCode", "Item code", true, lookup: "item"), CT("itemName", "Item name"), CT("unit", "Unit"),
                    N("quantity", "Quantity", true), C("balance", "Balance before issue")),
                Tbl("rolls", "Rolls issued", false, T("rollNumber", "Roll no.", true), T("lotNumber", "Lot / dye lot"), CT("itemCode", "Item"), CT("color", "Colour"),
                    N("quantity", "Quantity", true), C("remaining", "On the roll before issue")),
                Remarks,
            }),
        new("store.stock_register", "Fabric / Accessories Stock Register", DocumentCategories.Store,
            "Every receipt and issue of a period with running balances, from the stock ledger.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Range, Generated: true,
            Parameters: new[] { S("itemCategory", "Item category", false, "ALL", "FABRIC", "ACCESSORIES", "TRIMS", "PACKING", "CHEMICALS", "OTHER") },
            Keywords: new[] { "stock register", "bin card", "ledger" },
            Fields: new[]
            {
                CT("itemCategory", "Item category"), C("receipts", "Received (qty)"), C("issues", "Issued (qty)"),
                GTbl("rows", "Movements", CT("date", "Date"), CT("itemCode", "Item"), CT("itemName", "Name"), CT("document", "Document"), CT("counterparty", "From / to"),
                    C("received", "In"), C("issued", "Out"), C("balance", "Balance")),
                Remarks,
            }),
        new("store.stock_balance", "Stock Balance Report", DocumentCategories.Store,
            "Balance of every store item at the end of a day, with items below their reorder level.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true, DefaultAutoGenerate: false,
            Keywords: new[] { "stock balance", "closing stock", "inventory balance" },
            Fields: new[]
            {
                C("items", "Items", FieldKind.Integer), C("belowReorder", "Below reorder level", FieldKind.Integer),
                GTbl("rows", "Items", CT("itemCode", "Item"), CT("itemName", "Name"), CT("category", "Category"), CT("unit", "Unit"), C("received", "Received"),
                    C("issued", "Issued"), C("balance", "Balance"), C("rolls", "Rolls in stock", FieldKind.Integer), C("reorderLevel", "Reorder level"), CT("flag", "Flag")),
                Remarks,
            }),

        // ── Quality ─────────────────────────────────────────────────────────
        Qc("qc.inline", "Inline Inspection Report", "Inline", new[] { "inline inspection", "in-line", "roving" }),
        Qc("qc.endline", "End-line Inspection Report", "EndOfLine", new[] { "end line", "end-line", "endline" }),
        Qc("qc.final", "Final Inspection Report", "Final", new[] { "final inspection", "pre-shipment", "fri" }),
        new("qc.defect", "Defect Report", DocumentCategories.Quality,
            "Defects accepted by inspectors in a period, by category and severity, with defects per hundred units.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Range, Generated: true, LineOption: true,
            Keywords: new[] { "defect", "dhu", "defect analysis" },
            Fields: new[]
            {
                C("inspections", "Inspections", FieldKind.Integer), C("defects", "Defects", FieldKind.Integer), C("dhu", "Defects per 100 units", unit: "%"),
                GTbl("rows", "Defects by category", CT("category", "Category"), C("critical", "Critical", FieldKind.Integer), C("major", "Major", FieldKind.Integer),
                    C("minor", "Minor", FieldKind.Integer), C("total", "Total", FieldKind.Integer)),
                Remarks,
            }),
        new("qc.rework", "Rework Report", DocumentCategories.Quality,
            "Rework and rejects recorded with production output, and inspections decided as rework, in a period.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Range, Generated: true, LineOption: true,
            Keywords: new[] { "rework", "alter", "repair" },
            Fields: new[]
            {
                C("good", "Good pieces", FieldKind.Integer), C("rework", "Rework", FieldKind.Integer), C("reject", "Rejected", FieldKind.Integer), C("reworkRate", "Rework rate", unit: "%"),
                C("inspectionsRework", "Inspections decided rework", FieldKind.Integer),
                GTbl("rows", "By line and order", CT("line", "Line"), CT("order", "Order"), C("good", "Good", FieldKind.Integer), C("rework", "Rework", FieldKind.Integer),
                    C("reject", "Reject", FieldKind.Integer), C("reworkRate", "Rework %")),
                Remarks,
            }),
        new("qc.aql", "AQL Report", DocumentCategories.Quality,
            "Acceptance sampling (ISO 2859-1, single sampling, normal inspection): sample size and accept / reject numbers are calculated, any critical defect fails the lot.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, LineOption: true,
            Keywords: new[] { "aql", "acceptance quality", "sampling", "lot size" },
            Fields: new[]
            {
                T("orderReference", "Order / PO", true, lookup: "merch_order"), T("buyer", "Buyer"), T("style", "Style"), D("inspectionDate", "Inspection date", true),
                I("lotSize", "Lot size (pcs)", true), S("inspectionLevel", "Inspection level", true, "I", "II", "III"),
                S("aqlMajor", "AQL major", true, "1.0", "1.5", "2.5", "4.0", "6.5"), S("aqlMinor", "AQL minor", true, "1.0", "1.5", "2.5", "4.0", "6.5"),
                I("criticalFound", "Critical defects found", true), I("majorFound", "Major defects found", true), I("minorFound", "Minor defects found", true),
                CT("codeLetter", "Sample size code letter"), C("sampleSize", "Sample size", FieldKind.Integer),
                C("majorAccept", "Major Ac", FieldKind.Integer), C("majorReject", "Major Re", FieldKind.Integer), C("minorAccept", "Minor Ac", FieldKind.Integer), C("minorReject", "Minor Re", FieldKind.Integer),
                CT("result", "Result"), T("inspector", "Inspector", true), Remarks,
            }),
        new("qc.fabric_inspection", "Fabric Inspection (4-Point)", DocumentCategories.Quality,
            "Incoming fabric inspected roll by roll with the 4-point system (after ASTM D5430): defects counted as 1, 2, 3 or 4 points; points per 100 square yards = points × 3600 ÷ (inspected yards × cuttable width in inches), against the acceptance limit (40 unless the buyer sets another). Length and width shortages against the ticket are flagged.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "reportNo",
            Keywords: new[] { "4 point", "four point", "4-point", "fabric inspection", "points per 100" },
            Fields: new[]
            {
                T("reportNo", "Report no.", true), D("inspectionDate", "Inspection date", true), T("supplier", "Supplier", true, lookup: "supplier"),
                T("grnReference", "GRN / challan no."), T("buyerPo", "Buyer PO / order", lookup: "merch_order"), T("itemCode", "Fabric item code", lookup: "item"),
                T("fabric", "Fabric (construction / GSM)", true), T("color", "Colour"), N("acceptLimit", "Acceptance limit", unit: "pts / 100 sq yd"),
                I("rollsReceived", "Rolls received"),
                Tbl("rolls", "Rolls inspected", true, T("rollNumber", "Roll no.", true), T("lotNumber", "Lot / dye lot"), T("shade", "Shade"),
                    N("ticketLengthYd", "Ticket length (yd)", true), N("actualLengthYd", "Inspected length (yd)", true), N("ticketWidthIn", "Ticket width (in)"),
                    N("cuttableWidthIn", "Cuttable width (in)", true), I("points1", "1-pt defects"), I("points2", "2-pt defects"), I("points3", "3-pt defects"), I("points4", "4-pt defects"),
                    C("points", "Points", FieldKind.Integer), C("pointsPer100", "Points / 100 sq yd"), CT("result", "Result")),
                C("rollsInspected", "Rolls inspected", FieldKind.Integer), C("rollsFailed", "Rolls failed", FieldKind.Integer), C("inspectedYards", "Yards inspected"),
                C("totalPoints", "Total points", FieldKind.Integer), C("averagePer100", "Average points / 100 sq yd"), C("inspectedPct", "Share of rolls inspected"),
                CT("lotResult", "Lot result"), T("inspector", "Inspector", true), Remarks,
            }),
        new("qc.capa", "CAPA Report", DocumentCategories.Quality,
            "Corrective and preventive action for a quality problem.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, LineOption: true,
            Keywords: new[] { "capa", "corrective action", "preventive action", "root cause" },
            Fields: new[]
            {
                A("problem", "Problem", true), S("source", "Source", true, "INSPECTION", "AUDIT", "CUSTOMER_COMPLAINT", "INTERNAL"), T("reference", "Related reference"),
                A("rootCause", "Root cause", true), A("correctiveAction", "Corrective action", true), A("preventiveAction", "Preventive action", true),
                T("owner", "Responsible person", true), D("dueDate", "Due date", true), S("status", "Status", true, "OPEN", "IN_PROGRESS", "CLOSED"), A("verification", "Verification of effectiveness"),
            }),

        // ── Merchandising ───────────────────────────────────────────────────
        new("merch.po", "Purchase Order (PO)", DocumentCategories.Merchandising,
            "The buyer's purchase order, filled from the buyer order when it exists; totals are calculated.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.None, Generated: false, NumberField: "poNumber",
            Keywords: new[] { "purchase order", "p.o.", "po no", "order confirmation" },
            Fields: new[]
            {
                T("buyer", "Buyer", true), T("poNumber", "PO number", true, lookup: "merch_order"), T("style", "Style"), T("description", "Product description"),
                I("quantity", "Order quantity", true), S("unit", "Unit", false, "pcs", "dozen", "sets", "packs"), N("unitPrice", "Unit price"), T("currency", "Currency"),
                D("deliveryDate", "Delivery date", true), T("destination", "Destination"),
                Tbl("breakdown", "Colour × size breakdown", false, T("color", "Colour", true), T("size", "Size", true), I("quantity", "Quantity", true)),
                C("breakdownTotal", "Breakdown total", FieldKind.Integer), C("totalValue", "Order value"), Remarks,
            }),
        new("merch.order_sheet", "Order Sheet", DocumentCategories.Merchandising,
            "Internal order sheet for production: style, fabric, colours, sizes and delivery, filled from the buyer order.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "poNumber",
            Keywords: new[] { "order sheet", "order summary", "production order sheet" },
            Fields: new[]
            {
                T("buyer", "Buyer", true), T("poNumber", "PO number", true, lookup: "merch_order"), T("style", "Style", true), T("description", "Description"),
                I("quantity", "Order quantity", true), D("deliveryDate", "Delivery date", true), T("fabric", "Fabric"), N("gsm", "GSM"), T("sizeRange", "Size range"),
                Tbl("breakdown", "Colour × size breakdown", false, T("color", "Colour", true), T("size", "Size", true), I("quantity", "Quantity", true)),
                C("breakdownTotal", "Breakdown total", FieldKind.Integer), A("specialInstructions", "Special instructions"),
            }),
        new("merch.bom", "Bill of Materials (BOM)", DocumentCategories.Merchandising,
            "Materials of a style with consumption and wastage; required quantities and costs are calculated for the order quantity.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "bill of material", "bom", "consumption" },
            Fields: new[]
            {
                T("style", "Style", true), T("buyer", "Buyer"), T("poNumber", "PO number", lookup: "merch_order"), I("orderQuantity", "Order quantity (pcs)", true),
                Tbl("items", "Materials", true, T("material", "Material", true), S("type", "Type", false, "FABRIC", "ACCESSORIES", "TRIMS", "PACKING", "OTHER"), T("unit", "Unit", true),
                    N("consumption", "Consumption / pc", true), N("wastagePct", "Wastage %"), C("requiredQty", "Required qty"), N("unitCost", "Unit cost"), C("totalCost", "Total cost")),
                C("materialCost", "Material cost (order)"), C("costPerPiece", "Material cost / pc"), Remarks,
            }),
        new("merch.costing", "Costing Sheet", DocumentCategories.Merchandising,
            "Cost build-up of a style (per piece or per dozen) with commercial cost and margin; FOB is calculated and checked against the quoted price.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.None, Generated: false,
            Keywords: new[] { "costing", "cost sheet", "fob", "cm cost" },
            Fields: new[]
            {
                T("style", "Style", true), T("buyer", "Buyer"), T("currency", "Currency", true), S("basis", "Costing basis", true, "PER_PIECE", "PER_DOZEN"),
                Tbl("lines", "Cost lines", true, T("component", "Component", true), S("category", "Category", false, "FABRIC", "TRIMS", "CM", "WASHING", "PRINT_EMBROIDERY", "TESTING", "FREIGHT", "OVERHEAD", "OTHER"),
                    N("amount", "Amount", true)),
                N("commercialPct", "Commercial cost %"), N("marginPct", "Margin %"), N("quotedPrice", "Quoted price"),
                C("totalCost", "Total cost"), C("commercialCost", "Commercial cost"), C("fobPrice", "FOB price"), C("fobPerPiece", "FOB per piece"), Remarks,
            }),
        new("merch.sample", "Sample Submission", DocumentCategories.Merchandising,
            "One sample sent to the buyer (lab dip, strike-off, trims, proto, fit, size set, PP, TOP or shipment sample) and the buyer's reply. Filed when sent; revise it when the buyer answers. A reply past its due date is flagged.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.None, Generated: false, NumberField: "sampleRef",
            Keywords: new[] { "sample submission", "lab dip", "strike off", "pp sample", "fit sample", "size set", "sample approval" },
            Fields: new[]
            {
                T("sampleRef", "Sample ref.", true), T("buyerPo", "Buyer PO / order", true, lookup: "merch_order"), CT("buyer", "Buyer"), T("style", "Style"),
                S("sampleType", "Sample", true, SampleTracking.Types), I("round", "Submission no."), T("color", "Colour"), T("size", "Size"),
                D("sentOn", "Sent on", true), T("courier", "Courier / AWB no."), D("replyDueBy", "Reply due by"),
                S("buyerStatus", "Buyer's decision", true, SampleTracking.Statuses), D("decisionOn", "Decided on"), A("buyerComments", "Buyer's comments"), Remarks,
            }),
        new("merch.sample_status", "Sample Approval Status", DocumentCategories.Merchandising,
            "Every sample's latest submission (per buyer order, sample type and colour) as of a day: waiting, overdue, rejected or approved, and the active buyer orders delivering within 45 days without an approved PP sample.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "sample status", "sample tracker", "approval status" },
            Fields: new[]
            {
                C("pending", "Waiting for the buyer", FieldKind.Integer), C("overdue", "Reply overdue", FieldKind.Integer), C("rejected", "Rejected (resubmit)", FieldKind.Integer),
                C("ppMissing", "Orders without PP approval", FieldKind.Integer),
                GTbl("rows", "Samples", CT("buyerPo", "Buyer PO"), CT("buyer", "Buyer"), CT("sampleType", "Sample"), CT("color", "Colour"), C("round", "Round", FieldKind.Integer),
                    CT("sentOn", "Sent"), CT("status", "Buyer's decision"), C("daysWaiting", "Days waiting", FieldKind.Integer), CT("flag", "Flag"), CT("document", "Document")),
                GTbl("ppGaps", "Orders delivering soon without PP approval", CT("buyerPo", "Buyer PO"), CT("buyer", "Buyer"), CT("deliveryDate", "Delivery"), CT("ppStatus", "PP sample")),
                Remarks,
            }),
        new("merch.buyer_instruction", "Buyer Instruction Sheet", DocumentCategories.Merchandising,
            "The buyer's labelling, packing, quality and shipping instructions for an order.",
            DocumentRisks.Low, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "buyer instruction", "packing instruction", "labeling instruction", "shipping mark" },
            Fields: new[]
            {
                T("buyer", "Buyer", true), T("poNumber", "PO number", lookup: "merch_order"), T("style", "Style"),
                Tbl("instructions", "Instructions", true, S("area", "Area", true, "LABELING", "PACKING", "QUALITY", "SHIPPING", "OTHER"), T("instruction", "Instruction", true)),
                Remarks,
            }),

        // ── Compliance ──────────────────────────────────────────────────────
        new("compliance.audit", "Compliance Audit Report", DocumentCategories.Compliance,
            "Findings of a social, environmental, buyer or fire / electrical audit with corrective actions.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.None, Generated: false,
            Keywords: new[] { "compliance audit", "social audit", "bsci", "wrap", "sedex", "audit report" },
            Fields: new[]
            {
                S("auditType", "Audit type", true, "SOCIAL", "ENVIRONMENTAL", "BUYER", "INTERNAL", "FIRE_ELECTRICAL"), T("auditor", "Auditor / body", true), D("auditDate", "Audit date", true), T("scope", "Scope"),
                Tbl("findings", "Findings", false, T("area", "Area"), T("finding", "Finding", true), S("severity", "Severity", true, "CRITICAL", "MAJOR", "MINOR", "OBSERVATION"),
                    T("correctiveAction", "Corrective action"), T("owner", "Owner"), D("dueDate", "Due"), S("status", "Status", false, "OPEN", "CLOSED")),
                C("critical", "Critical", FieldKind.Integer), C("major", "Major", FieldKind.Integer), C("minor", "Minor", FieldKind.Integer), C("open", "Open findings", FieldKind.Integer),
                S("overallResult", "Overall result", true, "PASS", "CONDITIONAL", "FAIL"), A("summary", "Summary"),
            }),
        new("compliance.safety", "Safety Inspection Report", DocumentCategories.Compliance,
            "Fire, electrical, building and workplace safety checklist of an area.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "safety inspection", "fire safety", "electrical safety", "checklist" },
            Fields: new[]
            {
                D("inspectionDate", "Inspection date", true), T("inspector", "Inspector", true), T("area", "Area / floor", true),
                Tbl("checklist", "Checklist", true, T("item", "Item", true), S("result", "Result", true, "OK", "NOT_OK", "NA"), T("remark", "Remark")),
                C("notOk", "Items not OK", FieldKind.Integer), A("actionsRequired", "Actions required"),
            }),
        new("compliance.training", "Training Record", DocumentCategories.Compliance,
            "A training session and its attendees (names filled from the worker directory).",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.None, Generated: false,
            Keywords: new[] { "training record", "training attendance", "awareness training" },
            Fields: new[]
            {
                T("title", "Training", true), T("trainer", "Trainer", true), D("trainingDate", "Date", true), N("durationHours", "Duration (hours)", true), T("topic", "Topics"),
                Tbl("attendees", "Attendees", true, T("workerCode", "Worker ID", true, lookup: "worker"), CT("name", "Name"), B("signedOff", "Signed")),
                C("attendeeCount", "Attendees", FieldKind.Integer), Remarks,
            }),

        new("compliance.fire_drill", "Fire Drill Record", DocumentCategories.Compliance,
            "One fire / evacuation drill: alarm to everyone out (minutes calculated) against the target, people counted at the assembly point against the people inside, observations and corrective actions. A slow evacuation or people not accounted for needs a corrective action; a next drill more than 6 months later, or a gap of more than 6 months since the last approved drill, is flagged.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "fire drill", "evacuation drill", "mock drill", "fire evacuation" },
            Fields: new[]
            {
                D("drillDate", "Drill date", true), S("drillType", "Drill", true, "ANNOUNCED", "UNANNOUNCED", "NIGHT_SHIFT"), T("shift", "Shift"), T("building", "Building / floors", true),
                T("alarmTime", "Alarm (HH:mm)", true), T("allClearTime", "Everyone out (HH:mm)", true), N("targetMinutes", "Target (min)"), C("evacuationMinutes", "Evacuation (min)"),
                I("peopleInside", "People inside", true), I("peopleCounted", "Counted at the assembly point", true), C("accountedPct", "Accounted for", unit: "%"),
                I("exitsUsed", "Exits used"), A("observations", "Observations"), A("correctiveActions", "Corrective actions"),
                T("conductedBy", "Conducted by", true), T("observer", "Fire service / external observer"), D("nextDrillDue", "Next drill due"), Remarks,
            }),
        new("compliance.license", "License / Certificate", DocumentCategories.Compliance,
            "A license, permit or certification the factory must keep valid (trade, factory, fire, boiler, environment, ETP, bond, IRC / ERC, BGMEA, building safety, BSCI / WRAP / Sedex and other buyer certifications), with its expiry. Reminders go out 30, 15 and 7 days before it expires and when it has expired; a renewal is a new document with the new expiry.",
            // No number-based duplicate key: a renewal often keeps the license number.
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "trade license", "fire license", "boiler certificate", "environment clearance", "certificate", "license no", "valid until", "expiry" },
            Fields: new[]
            {
                S("licenseType", "Type", true, "TRADE_LICENSE", "FACTORY_LICENSE", "FIRE_LICENSE", "BOILER_CERTIFICATE", "ENVIRONMENT_CLEARANCE", "ETP_APPROVAL", "BOND_LICENSE", "IRC_ERC", "BGMEA_MEMBERSHIP", "BUILDING_SAFETY", "BUYER_CERTIFICATION", "OTHER"),
                T("name", "License / certificate", true), T("licenseNo", "Number", true), T("issuingAuthority", "Issued by", true),
                D("issuedOn", "Issued on", true), D("expiresOn", "Expires on", true), T("responsible", "Responsible person"),
                C("daysLeft", "Days left", FieldKind.Integer), CT("status", "Status"), Remarks,
            }),
        new("compliance.expiry_register", "License & Certificate Expiry Register", DocumentCategories.Compliance,
            "Every current license and certificate of the factory on a day, from the approved license documents: expiry, days left and status (valid, due soon within 30 days, expired). A renewal replaces the earlier license of the same type and name.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "license register", "certificate register", "expiry register", "renewal" },
            Fields: new[]
            {
                C("licenses", "Licenses", FieldKind.Integer), C("dueSoon", "Due within 30 days", FieldKind.Integer), C("expired", "Expired", FieldKind.Integer),
                GTbl("rows", "Licenses and certificates", CT("licenseType", "Type"), CT("name", "Name"), CT("licenseNo", "Number"), CT("issuingAuthority", "Issued by"),
                    CT("responsible", "Responsible"), CT("expiresOn", "Expires on"), C("daysLeft", "Days left", FieldKind.Integer), CT("status", "Status"), CT("document", "Document")),
                Remarks,
            }),

        // ── Commercial ──────────────────────────────────────────────────────
        new("commercial.invoice", "Commercial Invoice", DocumentCategories.Commercial,
            "Invoice to the buyer; amounts and totals are calculated and checked against the buyer order and the packing list.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.None, Generated: false, NumberField: "invoiceNo",
            Keywords: new[] { "commercial invoice", "invoice no", "invoice" },
            Fields: new[]
            {
                T("invoiceNo", "Invoice no.", true), D("invoiceDate", "Invoice date", true), T("buyer", "Buyer", true), T("poNumber", "PO number", true, lookup: "merch_order"),
                T("currency", "Currency", true), T("lcNumber", "L/C number"), T("paymentTerms", "Payment terms"), T("incoterm", "Incoterm"), T("destination", "Destination"),
                Tbl("lines", "Lines", true, T("description", "Description", true), T("style", "Style"), I("quantity", "Quantity", true), T("unit", "Unit"),
                    N("unitPrice", "Unit price", true), C("amount", "Amount")),
                C("totalQuantity", "Total quantity", FieldKind.Integer), C("totalAmount", "Total amount"), Remarks,
            }),
        new("commercial.packing_list", "Packing List", DocumentCategories.Commercial,
            "Cartons of a shipment by range, colour and size; carton and piece counts and weights are totalled and checked against the invoice.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "packingListNo",
            Keywords: new[] { "packing list", "carton", "ctn no" },
            Fields: new[]
            {
                T("packingListNo", "Packing list no.", true), T("invoiceNo", "Invoice no.", true), T("buyer", "Buyer"), T("poNumber", "PO number", lookup: "merch_order"),
                Tbl("cartons", "Cartons", true, I("cartonFrom", "Carton from", true), I("cartonTo", "Carton to", true), T("color", "Colour"), T("size", "Size"),
                    I("piecesPerCarton", "Pcs / carton", true), N("netKg", "Net kg / carton"), N("grossKg", "Gross kg / carton"), C("cartons", "Cartons", FieldKind.Integer), C("pieces", "Pieces", FieldKind.Integer)),
                C("totalCartons", "Total cartons", FieldKind.Integer), C("totalPieces", "Total pieces", FieldKind.Integer), C("totalNetKg", "Total net kg"), C("totalGrossKg", "Total gross kg"),
                Remarks,
            }),
        new("commercial.shipment", "Shipment Documents", DocumentCategories.Commercial,
            "Bill of lading / airway bill details of a shipment, linked to its invoice and packing list.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "blNumber",
            Keywords: new[] { "bill of lading", "airway bill", "awb", "b/l", "shipment" },
            Fields: new[]
            {
                T("invoiceNo", "Invoice no.", true), T("packingListNo", "Packing list no.", true), S("mode", "Mode", true, "SEA", "AIR", "ROAD"), T("blNumber", "B/L or AWB no.", true),
                T("carrier", "Vessel / flight"), T("containerNo", "Container no."), T("portOfLoading", "Port of loading"), T("portOfDischarge", "Port of discharge"),
                D("etd", "ETD", true), D("eta", "ETA"), T("forwarder", "Forwarder"), Remarks,
            }),

        new("commercial.export_lc", "Export LC (Master LC)", DocumentCategories.Commercial,
            "The buyer's export letter of credit: value with tolerance, latest shipment and expiry dates and the presentation period. Invoices, shipments, back-to-back LCs and bank submissions quoting it are checked against it.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "lcNumber",
            Keywords: new[] { "letter of credit", "export lc", "master lc", "documentary credit", "l/c no" },
            Fields: new[]
            {
                T("lcNumber", "LC number", true), D("issueDate", "Issue date", true), T("buyer", "Buyer / applicant", true), T("issuingBank", "Issuing bank", true),
                T("advisingBank", "Advising / negotiating bank"), T("currency", "Currency", true), N("lcValue", "LC value", true), N("tolerancePct", "Tolerance ±%"),
                D("latestShipmentDate", "Latest shipment date", true), D("expiryDate", "Expiry date", true), I("presentationDays", "Presentation period (days)"),
                S("partialShipment", "Partial shipment", false, "ALLOWED", "NOT_ALLOWED"), S("transhipment", "Transhipment", false, "ALLOWED", "NOT_ALLOWED"),
                T("portOfLoading", "Port of loading"), T("portOfDischarge", "Port of discharge"), T("buyerPoNumbers", "Buyer POs covered"),
                C("maxValue", "Value with tolerance"), Remarks,
            }),
        new("commercial.btb_lc", "Back-to-Back LC", DocumentCategories.Commercial,
            "An import LC opened to a supplier against a master export LC. All back-to-back LCs of a master LC above 75 % of its value, and a value above the supplier's PI, are warned.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "btbLcNumber",
            Keywords: new[] { "back to back", "back-to-back", "btb lc", "import lc" },
            Fields: new[]
            {
                T("btbLcNumber", "BTB LC number", true), T("masterLcNumber", "Master LC number", true), D("openingDate", "Opening date", true),
                T("supplier", "Supplier / beneficiary", true), T("bank", "Opening bank", true), T("piNumber", "Supplier PI number"),
                T("currency", "Currency", true), N("value", "LC value", true), I("maturityDays", "Usance / maturity (days)"), D("expiryDate", "Expiry date"), Remarks,
            }),
        new("commercial.ud", "Utilization Declaration (UD / UP)", DocumentCategories.Commercial,
            "The BGMEA utilization declaration (or permission) of a master LC: garments to export and the imported materials used, with the back-to-back LC of each.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "udNumber",
            Keywords: new[] { "utilization declaration", "utilization permission", "ud no", "up no", "bgmea" },
            Fields: new[]
            {
                T("udNumber", "UD / UP number", true), D("udDate", "Date", true), S("kind", "Kind", true, "UD", "UP"), T("masterLcNumber", "Master LC number", true),
                T("bgmeaReference", "BGMEA reference"), I("garmentQuantity", "Garments to export (pcs)", true),
                Tbl("materials", "Imported materials", false, T("material", "Material", true), T("unit", "Unit", true), N("quantity", "Quantity", true), T("btbLcNumber", "BTB LC")),
                Remarks,
            }),
        new("commercial.exp", "EXP Form", DocumentCategories.Commercial,
            "The Bangladesh Bank export form of a shipment; its value and currency are checked against the commercial invoice.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "expNumber",
            Keywords: new[] { "exp form", "exp no", "export permit" },
            Fields: new[]
            {
                T("expNumber", "EXP number", true), D("expDate", "EXP date", true), T("invoiceNo", "Invoice no.", true), T("lcNumber", "LC / contract number"),
                T("currency", "Currency", true), N("invoiceValue", "Invoice value", true), T("bank", "Authorised dealer bank"), Remarks,
            }),
        new("commercial.lc_amendment", "LC Amendment", DocumentCategories.Commercial,
            "An amendment to an export LC: new value, tolerance, latest shipment date, expiry, presentation period or shipment terms, and whether the factory accepted it. Once approved and accepted, every check against the LC (invoices, shipments, bank submissions, back-to-back LCs) and the LC Position use the amended terms.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "amendmentNo",
            Keywords: new[] { "lc amendment", "amendment to the credit", "amendment no", "amendment to lc" },
            Fields: new[]
            {
                T("amendmentNo", "Amendment no.", true), T("lcNumber", "LC number", true), D("amendmentDate", "Amendment date", true),
                S("acceptance", "Factory's decision", true, LcAmendments.Pending, LcAmendments.Accepted, LcAmendments.Rejected),
                N("newLcValue", "New LC value"), N("newTolerancePct", "New tolerance ±%"), D("newLatestShipmentDate", "New latest shipment date"),
                D("newExpiryDate", "New expiry date"), I("newPresentationDays", "New presentation period (days)"),
                S("partialShipment", "Partial shipment", false, "ALLOWED", "NOT_ALLOWED"), S("transhipment", "Transhipment", false, "ALLOWED", "NOT_ALLOWED"),
                A("otherChanges", "Other changes"),
                C("previousLcValue", "LC value before"), CT("previousLatestShipmentDate", "Latest shipment before"), CT("previousExpiryDate", "Expiry before"), Remarks,
            }),
        new("commercial.bill_of_exchange", "Bill of Exchange", DocumentCategories.Commercial,
            "The draft drawn for an export invoice under an LC, at sight or usance: its amount and currency are checked against the commercial invoice, and the LC's currency and expiry; a draft drawn on the buyer (the applicant) instead of a bank, or a second draft for the same invoice, is flagged.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "billNo",
            Keywords: new[] { "bill of exchange", "sight draft", "usance draft", "draft no" },
            Fields: new[]
            {
                T("billNo", "Bill no.", true), D("billDate", "Bill date", true), T("invoiceNo", "Invoice no.", true), T("lcNumber", "LC number"),
                T("drawee", "Drawee (bank)", true), T("currency", "Currency", true), N("amount", "Amount", true),
                S("tenor", "Tenor", true, "AT_SIGHT", "USANCE"), I("usanceDays", "Usance (days)"), Remarks,
            }),
        new("commercial.bank_submission", "Bank Submission & Realization", DocumentCategories.Commercial,
            "Export documents presented to the bank for an invoice and the proceeds realized: late presentation (after the LC's presentation period or expiry) and short realization are flagged.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "invoiceNo",
            Keywords: new[] { "bank submission", "document submission", "realization", "proceeds realized", "fdbc" },
            Fields: new[]
            {
                T("invoiceNo", "Invoice no.", true), T("lcNumber", "LC number"), T("bank", "Bank", true), D("submittedOn", "Submitted on", true),
                T("bankReference", "Bank reference (FDBC no.)"), T("currency", "Currency", true), N("billValue", "Bill value", true),
                A("discrepancies", "Discrepancies noted by the bank"), D("realizedOn", "Realized on"), N("realizedAmount", "Realized amount"),
                C("shortfall", "Short realized"), C("daysToRealize", "Days to realize", FieldKind.Integer), Remarks,
            }),
        new("commercial.lc_position", "LC Position", DocumentCategories.Commercial,
            "Every approved export LC on a day: value with tolerance, invoiced against it, back-to-back LCs opened (and their share of the LC value), presented to the bank, realized and outstanding, from the approved commercial documents.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "lc position", "lc status", "btb utilization" },
            Fields: new[]
            {
                C("lcs", "Export LCs", FieldKind.Integer), C("expired", "Expired with value undrawn", FieldKind.Integer),
                GTbl("rows", "Export LCs", CT("lcNumber", "LC"), CT("buyer", "Buyer"), CT("currency", "Cur."), C("lcValue", "LC value"), C("invoiced", "Invoiced"),
                    C("btbOpened", "BTB opened"), C("btbPct", "BTB % of LC"), C("submitted", "Presented"), C("realized", "Realized"), C("outstanding", "Awaiting realization"),
                    CT("expiryDate", "Expiry"), CT("status", "Status")),
                Remarks,
            }),

        // ── Procurement ──
        new("procurement.supplier", "Supplier Registration", DocumentCategories.Procurement,
            "A supplier on the factory's approved supplier list: code, name, what it supplies, contact, currency, payment terms and its status (active, on hold, blacklisted). Once approved, supplier POs, bookings, PIs, GRNs, supplier bills and fabric inspections pick the supplier from the list and warn when one isn't on it or isn't active.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "supplierCode",
            Keywords: new[] { "supplier registration", "vendor registration", "supplier profile", "approved supplier", "vendor enlistment" },
            Fields: new[]
            {
                T("supplierCode", "Supplier code", true), T("name", "Supplier name", true), S("category", "Supplies", true, SupplierList.Categories),
                S("status", "Status", true, SupplierList.Statuses), T("contactPerson", "Contact person"), T("phone", "Phone"), T("email", "Email"),
                A("address", "Address"), T("country", "Country"), T("currency", "Currency"), T("paymentTerms", "Payment terms"),
                T("tradeLicenseNo", "Trade license no."), T("taxId", "TIN / BIN"), Remarks,
            }),
        new("procurement.supplier_register", "Supplier Register", DocumentCategories.Procurement,
            "The approved supplier list as of a day: every registered supplier with its status, contact, currency and payment terms, and how many approved supplier POs it has with the date of the last one.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "supplier register", "supplier list", "vendor list", "approved supplier list" },
            Fields: new[]
            {
                C("suppliers", "Suppliers", FieldKind.Integer), C("active", "Active", FieldKind.Integer), C("onHold", "On hold", FieldKind.Integer), C("blacklisted", "Blacklisted", FieldKind.Integer),
                GTbl("rows", "Suppliers", CT("supplierCode", "Code"), CT("name", "Name"), CT("category", "Supplies"), CT("status", "Status"), CT("contactPerson", "Contact"),
                    CT("phone", "Phone"), CT("currency", "Currency"), CT("paymentTerms", "Payment terms"), C("purchaseOrders", "Supplier POs", FieldKind.Integer), CT("lastPoDate", "Last PO"), CT("document", "Document")),
                Remarks,
            }),
        new("procurement.supplier_po", "Supplier Purchase Order", DocumentCategories.Procurement,
            "An order to a supplier for fabric, trims or accessories; line amounts and totals are calculated. Goods received (GRN) quoting the PO number are checked against it.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "poNumber",
            Keywords: new[] { "supplier purchase order", "purchase order to supplier", "supplier po", "work order" },
            Fields: new[]
            {
                T("supplier", "Supplier", true, lookup: "supplier"), T("poNumber", "Supplier PO number", true), D("poDate", "PO date", true),
                T("buyerPo", "Buyer PO / order", lookup: "merch_order"), T("currency", "Currency", true), D("deliveryDate", "Delivery date", true),
                T("paymentTerms", "Payment terms"), T("deliveryTerms", "Delivery terms"),
                Tbl("items", "Items", true, T("itemCode", "Item code", lookup: "item"), T("description", "Description", true),
                    S("category", "Category", false, "FABRIC", "ACCESSORIES", "TRIMS", "PACKING", "CHEMICALS", "OTHER"), T("unit", "Unit", true),
                    N("quantity", "Quantity", true), N("unitPrice", "Unit price", true), C("amount", "Amount")),
                C("totalQuantity", "Total quantity"), C("totalValue", "Total value"), Remarks,
            }),
        new("procurement.booking", "Fabric / Trims Booking Sheet", DocumentCategories.Procurement,
            "Materials booked with a supplier for a buyer order: required against booked quantities, with amounts calculated. Under-booking is flagged.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "bookingNo",
            Keywords: new[] { "fabric booking", "trims booking", "accessories booking", "booking sheet" },
            Fields: new[]
            {
                T("supplier", "Supplier", true, lookup: "supplier"), T("bookingNo", "Booking no.", true), T("buyerPo", "Buyer PO / order", lookup: "merch_order"), T("style", "Style"),
                D("bookedOn", "Booked on", true), D("requiredBy", "Required in-house by", true),
                Tbl("items", "Materials", true, T("material", "Material", true), S("type", "Type", false, "FABRIC", "ACCESSORIES", "TRIMS", "PACKING", "OTHER"),
                    T("color", "Colour"), T("unit", "Unit", true), N("requiredQty", "Required", true), N("bookedQty", "Booked", true),
                    N("unitPrice", "Unit price"), C("amount", "Amount")),
                C("totalRequired", "Total required"), C("totalBooked", "Total booked"), C("totalAmount", "Total amount"), Remarks,
            }),
        new("procurement.delivery_status", "Supplier Delivery Status", DocumentCategories.Procurement,
            "Every line of the approved supplier POs against the goods received for it (approved GRNs quoting the PO number) up to a day: ordered, received, pending and late. Lines without an item code can't be matched and are listed as gaps.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: true,
            Keywords: new[] { "delivery status", "pending delivery", "supplier follow-up", "po status" },
            Fields: new[]
            {
                C("purchaseOrders", "Supplier POs", FieldKind.Integer), C("linesPending", "Lines pending", FieldKind.Integer), C("linesLate", "Lines late", FieldKind.Integer),
                GTbl("rows", "PO lines", CT("poNumber", "Supplier PO"), CT("supplier", "Supplier"), CT("deliveryDate", "Due"), CT("itemCode", "Item"),
                    CT("description", "Description"), CT("unit", "Unit"), C("ordered", "Ordered"), C("received", "Received"), C("pending", "Pending"), CT("status", "Status")),
                Remarks,
            }),
        new("procurement.pi", "Proforma Invoice (PI)", DocumentCategories.Procurement,
            "A supplier's proforma invoice, the basis of payment or a back-to-back LC; its total and currency are checked against the supplier PO.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "piNumber",
            Keywords: new[] { "proforma invoice", "pro-forma invoice", "pro forma", "p.i. no", "pi no" },
            Fields: new[]
            {
                T("supplier", "Supplier", true, lookup: "supplier"), T("piNumber", "PI number", true), D("piDate", "PI date", true), D("validUntil", "Valid until"),
                T("supplierPoNumber", "Supplier PO number"), T("currency", "Currency", true), T("paymentTerms", "Payment terms"),
                Tbl("lines", "Lines", true, T("description", "Description", true), T("unit", "Unit"), N("quantity", "Quantity", true), N("unitPrice", "Unit price", true), C("amount", "Amount")),
                C("totalQuantity", "Total quantity"), C("totalValue", "Total value"), Remarks,
            }),
        // ── Accounts & finance ──
        new("accounts.supplier_bill", "Supplier Bill", DocumentCategories.Accounts,
            "A supplier's bill, checked three ways before payment: against the supplier PO it quotes (value, currency, supplier) and, per item code, against the quantities received on approved GRNs.",
            DocumentRisks.High, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "billNo",
            Keywords: new[] { "supplier bill", "supplier invoice", "bill no", "vendor invoice" },
            Fields: new[]
            {
                T("supplier", "Supplier", true, lookup: "supplier"), T("billNo", "Bill number", true), D("billDate", "Bill date", true),
                T("supplierPoNumber", "Supplier PO number"), T("currency", "Currency", true), D("dueDate", "Payment due"),
                Tbl("lines", "Lines", true, T("itemCode", "Item code", lookup: "item"), T("description", "Description", true), T("unit", "Unit"),
                    N("quantity", "Quantity", true), N("unitPrice", "Unit price", true), C("amount", "Amount")),
                C("totalQuantity", "Total quantity"), C("totalValue", "Total value"), Remarks,
            }),
        new("accounts.payment_voucher", "Payment Voucher", DocumentCategories.Accounts,
            "A payment out of the factory: payee, method, amount and purpose, verified and then approved by different people. A referenced supplier bill is checked (amount, currency).",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.None, Generated: false, NumberField: "voucherNo",
            Keywords: new[] { "payment voucher", "debit voucher", "voucher no", "cash voucher" },
            Fields: new[]
            {
                T("voucherNo", "Voucher number", true), D("voucherDate", "Voucher date", true), T("payee", "Payee", true),
                S("paymentMethod", "Payment method", true, "CASH", "CHEQUE", "BANK_TRANSFER", "MOBILE_BANKING", "LC"),
                T("currency", "Currency", true), N("amount", "Amount", true), A("purpose", "Purpose"),
                T("billReference", "Supplier bill number"), T("bankAccount", "Bank account"), T("chequeNo", "Cheque number"), Remarks,
            }),
        new("accounts.salary_sheet", "Salary Sheet", DocumentCategories.Accounts,
            "Wages of a pay period per worker: gross (basic + allowances + overtime hours × rate) and net (gross − deductions) are calculated; present days and overtime are checked against the approved payroll input of the same period.",
            DocumentRisks.High, ApprovalLevels.ReviewAndApprove, PeriodKind.Range, Generated: false,
            Keywords: new[] { "salary sheet", "wage sheet", "pay sheet", "salary" },
            Fields: new[]
            {
                Tbl("rows", "Workers", true, T("workerCode", "Worker ID", true, lookup: "worker"), CT("name", "Name"),
                    I("presentDays", "Present days", true), N("basic", "Basic", true), N("allowances", "Allowances"),
                    N("otHours", "OT hours", unit: "h"), N("otRate", "OT rate / h"), N("deductions", "Deductions"), C("gross", "Gross"), C("net", "Net")),
                C("workers", "Workers", FieldKind.Integer), C("totalGross", "Total gross"), C("totalNet", "Total net"), Remarks,
            }),
        // ── Devices ──
        new("devices.log", "Device Log Report", DocumentCategories.Devices,
            "Device health of a period from the device event history: events, errors, warnings and offline periods per device.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Range, Generated: true,
            Keywords: new[] { "device log", "system log", "heartbeat" },
            Fields: new[]
            {
                C("devices", "Devices", FieldKind.Integer), C("events", "Events", FieldKind.Integer), C("errors", "Errors", FieldKind.Integer), C("offline", "Went offline", FieldKind.Integer),
                GTbl("devicesTable", "By device", CT("device", "Device"), CT("category", "Category"), C("events", "Events", FieldKind.Integer), C("errors", "Errors", FieldKind.Integer),
                    C("warnings", "Warnings", FieldKind.Integer), C("offline", "Offline", FieldKind.Integer), CT("simulated", "Simulated")),
                GTbl("issues", "Errors and warnings", CT("at", "When"), CT("device", "Device"), CT("type", "Event"), CT("severity", "Severity"), CT("message", "Message")),
                Remarks,
            }),
        // ── Maintenance ──
        new("maintenance.record", "Maintenance / Breakdown Record", DocumentCategories.Maintenance,
            "Preventive, breakdown or calibration work on one machine, filled from the machine register: for a breakdown the cause of the stoppage and the downtime, the parts replaced and their cost. A preventive record marks the plan's task as done.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false,
            Keywords: new[] { "maintenance", "machine repair", "service record", "breakdown", "machine breakdown" },
            Fields: new[]
            {
                T("machineCode", "Machine (asset tag)", true, lookup: "machine"), CT("machineType", "Machine type"), CT("brand", "Brand"), CT("serialNumber", "Serial no."),
                S("maintenanceType", "Type", true, "PREVENTIVE", "BREAKDOWN", "CALIBRATION"), D("maintenanceDate", "Date", true),
                S("breakdownCause", "Cause of the stoppage", false, MaintenancePlan.Causes), I("downtimeMinutes", "Downtime (min)"),
                T("pmTask", "Plan task done", help: "For preventive work: the task as written in the preventive maintenance plan. Empty = every planned task of this machine."),
                T("technician", "Technician", true), A("problem", "Problem"), A("actionTaken", "Action taken", true),
                Tbl("parts", "Parts replaced", false, T("part", "Part", true), N("quantity", "Qty", true), N("cost", "Cost")), C("partsCost", "Parts cost"),
                D("nextDueDate", "Next due"),
            }),
        new("maintenance.pm_plan", "Preventive Maintenance Plan", DocumentCategories.Maintenance,
            "Which machine needs which preventive task how often (weekly to yearly). The next due date of each task is calculated from the last time it was done; reminders go out a week before and when it is overdue. A newer approved plan replaces an older one task by task.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "planNo",
            Keywords: new[] { "preventive maintenance", "pm plan", "pm schedule", "maintenance schedule", "maintenance plan" },
            Fields: new[]
            {
                T("planNo", "Plan no.", true), D("effectiveFrom", "Effective from", true), T("responsible", "Responsible"),
                Tbl("tasks", "Tasks", true, T("machineCode", "Machine (asset tag)", true, lookup: "machine"), CT("machineType", "Machine type"),
                    T("task", "Task", true), S("frequency", "Every", true, MaintenancePlan.Frequencies), D("lastDoneOn", "Last done"), CT("nextDueOn", "Next due")),
                C("taskCount", "Tasks", FieldKind.Integer), C("machineCount", "Machines", FieldKind.Integer), Remarks,
            }),
        new("maintenance.spare_requisition", "Spare Parts Requisition", DocumentCategories.Maintenance,
            "Spare parts asked from the store for a breakdown, preventive work or to keep in hand: each part is checked against the store stock; parts the store doesn't hold must be bought.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.None, Generated: false, NumberField: "reqNo",
            Keywords: new[] { "spare parts", "spares requisition", "spare requisition", "parts request" },
            Fields: new[]
            {
                T("reqNo", "Requisition no.", true), D("requestedOn", "Requested on", true), S("purpose", "For", true, "BREAKDOWN", "PREVENTIVE", "STOCK_UP"),
                S("urgency", "Urgency", false, "NORMAL", "URGENT"), T("machineCode", "Machine (asset tag)", lookup: "machine"), CT("machineType", "Machine type"),
                Tbl("items", "Parts", true, T("itemCode", "Item code", lookup: "item"), T("description", "Part", true), T("unit", "Unit", true),
                    N("quantity", "Quantity", true), C("inStock", "In store"), N("unitCost", "Unit cost"), C("amount", "Amount")),
                C("totalAmount", "Total amount"), Remarks,
            }),
        new("maintenance.downtime_register", "Machine Downtime & PM Register", DocumentCategories.Maintenance,
            "Machine stoppages of a period from the approved breakdown records, by cause and by machine, with parts cost; and every preventive maintenance task with its next due date as of the period's last day (overdue and due soon first).",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Range, Generated: true,
            Keywords: new[] { "downtime register", "breakdown register", "machine downtime", "pm status" },
            Fields: new[]
            {
                C("breakdowns", "Breakdowns", FieldKind.Integer), C("downtimeMinutes", "Downtime (min)"), C("partsCost", "Parts cost"),
                C("pmOverdue", "PM overdue", FieldKind.Integer), C("pmDueSoon", "PM due within a week", FieldKind.Integer),
                GTbl("byCause", "Stoppages by cause", CT("cause", "Cause"), C("breakdowns", "Breakdowns", FieldKind.Integer), C("minutes", "Minutes")),
                GTbl("byMachine", "By machine", CT("machine", "Machine"), CT("machineType", "Type"), C("breakdowns", "Breakdowns", FieldKind.Integer),
                    C("minutes", "Minutes"), C("partsCost", "Parts cost")),
                GTbl("pm", "Preventive maintenance", CT("machine", "Machine"), CT("task", "Task"), CT("frequency", "Every"), CT("lastDone", "Last done"),
                    CT("nextDue", "Next due"), C("daysLeft", "Days left", FieldKind.Integer), CT("status", "Status"), CT("plan", "Plan")),
                Remarks,
            }),
        // ── Security & gate ──
        new("security.gate_log", "Gate Movement Log", DocumentCategories.Security,
            "One day's goods movements at the gate, each checked against its gate pass: the pass must exist and be approved, the direction and date must fit, and the count at the gate must match the pass (or what is still out on a returnable pass). A pass used twice to go out is flagged.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: false,
            Keywords: new[] { "gate movement", "gate log", "security log", "gate check" },
            Fields: new[]
            {
                Tbl("movements", "Movements", true, T("passNo", "Gate pass no.", true, lookup: "gate_pass"), S("direction", "Direction", true, "OUT", "IN"),
                    T("time", "Time (HH:mm)", true), T("vehicleNo", "Vehicle no."), N("countedQty", "Counted at the gate", true),
                    CT("party", "Party"), C("expectedQty", "On the pass"), CT("check", "Check"), T("checkedBy", "Checked by", true), T("note", "Note")),
                C("movementCount", "Movements", FieldKind.Integer), C("mismatches", "Count mismatches", FieldKind.Integer), C("notApproved", "Without an approved pass", FieldKind.Integer),
                Remarks,
            }),
        new("security.visitor_log", "Visitor Register", DocumentCategories.Security,
            "The visitors of one day: who, from where, whom they met, the visitor card and the time in and out. Visitors not signed out are flagged.",
            DocumentRisks.Low, ApprovalLevels.None, PeriodKind.Day, Generated: false,
            Keywords: new[] { "visitor register", "visitor log", "visitors book", "guest register" },
            Fields: new[]
            {
                Tbl("visitors", "Visitors", true, T("name", "Name", true), T("company", "Company / from"), T("contact", "Phone"), T("idNo", "ID / NID no."),
                    T("purpose", "Purpose", true), T("host", "To meet", true), T("timeIn", "In (HH:mm)", true), T("timeOut", "Out (HH:mm)"),
                    T("badgeNo", "Visitor card"), T("vehicleNo", "Vehicle no.")),
                C("visitorCount", "Visitors", FieldKind.Integer), C("stillInside", "Not signed out", FieldKind.Integer), Remarks,
            }),
    };

    private static DocumentTypeDef Stage(string code, string name, string description, string[] stages, string[] keywords)
    {
        var cols = new List<FieldDef> { CT("line", "Line"), CT("order", "Order"), CT("buyer", "Buyer") };
        cols.AddRange(stages.Select(s => C(s, StageLabel(s), FieldKind.Integer)));
        cols.Add(C("rework", "Rework", FieldKind.Integer));
        cols.Add(C("reject", "Reject", FieldKind.Integer));
        var fields = new List<FieldDef>();
        fields.AddRange(stages.Select(s => C(s, StageLabel(s) + " (pcs)", FieldKind.Integer)));
        fields.Add(C("rework", "Rework (pcs)", FieldKind.Integer));
        fields.Add(C("reject", "Rejected (pcs)", FieldKind.Integer));
        fields.Add(GTbl("rows", "By line and order", cols.ToArray()));
        fields.Add(Remarks);
        return new DocumentTypeDef(code, name, DocumentCategories.Production, description + " From the recorded production output of one day.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, fields, LineOption: true, Keywords: keywords);
    }

    public static string StageLabel(string stage) => stage switch
    {
        "cutting" => "Cut", "sewingInput" => "Sewing input", "sewingOutput" => "Sewing output", "finishing" => "Finished", "packing" => "Packed", _ => stage,
    };

    public static IReadOnlyList<string> Stages => StageColumns;

    private static DocumentTypeDef Qc(string code, string name, string stage, string[] keywords) =>
        new(code, name, DocumentCategories.Quality,
            $"{name.Replace(" Report", "")}s of one day from the QC inspections ({stage} stage): outcomes, accepted defects by severity, pending reviews.",
            DocumentRisks.Normal, ApprovalLevels.Single, PeriodKind.Day, Generated: true, LineOption: true, Keywords: keywords,
            Fields: new[]
            {
                C("inspections", "Inspections", FieldKind.Integer), C("pass", "Pass", FieldKind.Integer), C("rework", "Rework", FieldKind.Integer), C("reject", "Reject", FieldKind.Integer),
                C("pendingReview", "Not yet reviewed", FieldKind.Integer), C("defects", "Accepted defects", FieldKind.Integer),
                GTbl("rows", "Inspections", CT("reference", "Reference"), CT("line", "Line"), CT("order", "Order"), CT("product", "Product"), CT("outcome", "Outcome"),
                    C("critical", "Critical", FieldKind.Integer), C("major", "Major", FieldKind.Integer), C("minor", "Minor", FieldKind.Integer), CT("reviewedBy", "Reviewed by")),
                Remarks,
            });

    /// <summary>QC stage of a QC generator type.</summary>
    public static string? QcStage(string code) => code switch { "qc.inline" => "Inline", "qc.endline" => "EndOfLine", "qc.final" => "Final", _ => null };

    private static readonly Dictionary<string, DocumentTypeDef> ByCode = All.ToDictionary(t => t.Code, StringComparer.Ordinal);

    public static DocumentTypeDef? Get(string? code) => code is null ? null : ByCode.GetValueOrDefault(code);

    /// <summary>Field (top level) of a type.</summary>
    public static FieldDef? Field(DocumentTypeDef type, string key) => type.Fields.FirstOrDefault(f => f.Key == key);

    /// <summary>The approval level actually used: the factory's setting, else the type default; HIGH risk never goes without approval.</summary>
    public static string EffectiveApproval(DocumentTypeDef type, string? setting)
    {
        var level = setting is not null && ApprovalLevels.All.Contains(setting) ? setting : type.DefaultApproval;
        return type.Risk == DocumentRisks.High && level == ApprovalLevels.None ? ApprovalLevels.Single : level;
    }
}
