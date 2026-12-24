using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Rag;
using Microsoft.EntityFrameworkCore;
using Pgvector.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Persistence;

/// <summary>
/// Root EF Core DbContext for the bunonBrain backend. Every aggregate
/// matches a table in PostgreSQL; vector columns use the pgvector type.
/// </summary>
public class BunonBrainDbContext : DbContext
{
    private readonly EmbeddingProviderResolver? _resolver;

    public BunonBrainDbContext(
        DbContextOptions<BunonBrainDbContext> opts,
        EmbeddingProviderResolver? resolver = null) : base(opts)
    {
        _resolver = resolver;
    }

    public DbSet<FloorAlert>        FloorAlerts        => Set<FloorAlert>();
    public DbSet<LineBoardMetric>   LineBoardMetrics   => Set<LineBoardMetric>();
    public DbSet<QcDefect>          QcDefects          => Set<QcDefect>();
    public DbSet<SensorReading>     SensorReadings     => Set<SensorReading>();
    public DbSet<ManualDocument>    ManualDocuments    => Set<ManualDocument>();
    public DbSet<KnowledgeUsageEntry> KnowledgeUsageEntries => Set<KnowledgeUsageEntry>();
    public DbSet<KnowledgeUsageLimit> KnowledgeUsageLimits  => Set<KnowledgeUsageLimit>();
    public DbSet<DocumentChunk>     DocumentChunks     => Set<DocumentChunk>();
    public DbSet<PolicyDocument>    Policies           => Set<PolicyDocument>();
    public DbSet<AgentDefinition>   Agents             => Set<AgentDefinition>();
    public DbSet<Insight>           Insights           => Set<Insight>();
    public DbSet<VisionResult>      VisionResults      => Set<VisionResult>();
    public DbSet<ApprovalRequest>   Approvals          => Set<ApprovalRequest>();
    public DbSet<OrderRecord>       Orders             => Set<OrderRecord>();
    public DbSet<ProductRecord>     Products           => Set<ProductRecord>();
    public DbSet<CustomerRecord>    Customers          => Set<CustomerRecord>();
    public DbSet<SupplierRecord>    Suppliers          => Set<SupplierRecord>();
    public DbSet<InventoryRecord>   Inventory          => Set<InventoryRecord>();
    public DbSet<ActivityEvent>     ActivityEvents     => Set<ActivityEvent>();

    // Interactive demo (DEMO_MODE=true deployments only; empty elsewhere).
    public DbSet<DemoEnvironment>   DemoEnvironment    => Set<DemoEnvironment>();
    public DbSet<DemoSession>       DemoSessions       => Set<DemoSession>();
    public DbSet<User>               Users              => Set<User>();
    public DbSet<AuditLogEntry>      AuditLog           => Set<AuditLogEntry>();
    public DbSet<AiSettingsRecord>   AiSettings         => Set<AiSettingsRecord>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Inquiry>            Inquiries          => Set<Inquiry>();
    public DbSet<SiteSetting>        SiteSettings       => Set<SiteSetting>();
    public DbSet<Factory>                      Factories              => Set<Factory>();
    public DbSet<Role>                         Roles                  => Set<Role>();
    public DbSet<Permission>                   Permissions            => Set<Permission>();
    public DbSet<RolePermission>               RolePermissions        => Set<RolePermission>();
    public DbSet<UserRole>                     UserRoles              => Set<UserRole>();
    public DbSet<UserFactoryAssignment>        UserFactories          => Set<UserFactoryAssignment>();
    public DbSet<UserProductionLineAssignment> UserLines              => Set<UserProductionLineAssignment>();
    public DbSet<WorkerProfile>                Workers                => Set<WorkerProfile>();
    public DbSet<WorkerStatusChange>           WorkerStatusHistory    => Set<WorkerStatusChange>();
    public DbSet<WorkerCard>                   WorkerCards            => Set<WorkerCard>();
    public DbSet<Department>                   Departments            => Set<Department>();
    public DbSet<ProductionFloor>              ProductionFloors       => Set<ProductionFloor>();
    public DbSet<Workstation>                  Workstations           => Set<Workstation>();
    public DbSet<Machine>                      Machines               => Set<Machine>();
    public DbSet<WorkstationAssignment>        Assignments            => Set<WorkstationAssignment>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftBreak> ShiftBreaks => Set<ShiftBreak>();
    public DbSet<WorkerShiftAssignment> ShiftAssignments => Set<WorkerShiftAssignment>();
    public DbSet<AttendanceReader> AttendanceReaders => Set<AttendanceReader>();
    public DbSet<AttendanceEvent> AttendanceEvents => Set<AttendanceEvent>();
    public DbSet<AttendanceSession> AttendanceSessions => Set<AttendanceSession>();
    public DbSet<BreakSession> BreakSessions => Set<BreakSession>();
    public DbSet<OvertimeRequest> OvertimeRequests => Set<OvertimeRequest>();
    public DbSet<OvertimeApproval> OvertimeApprovals => Set<OvertimeApproval>();
    public DbSet<AttendanceCorrection> AttendanceCorrections => Set<AttendanceCorrection>();
    public DbSet<AttendancePolicy> AttendancePolicies => Set<AttendancePolicy>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<CameraSource> CameraSources => Set<CameraSource>();
    public DbSet<CameraCoverage> CameraCoverage => Set<CameraCoverage>();
    public DbSet<CameraZone> CameraZones => Set<CameraZone>();
    public DbSet<CameraZoneRevision> CameraZoneRevisions => Set<CameraZoneRevision>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceHeartbeat> DeviceHeartbeats => Set<DeviceHeartbeat>();
    public DbSet<DeviceEvent> DeviceEvents => Set<DeviceEvent>();
    public DbSet<MonitoringEvent> MonitoringEvents => Set<MonitoringEvent>();
    public DbSet<MonitoringEventReview> MonitoringEventReviews => Set<MonitoringEventReview>();
    public DbSet<MonitoringAlert> MonitoringAlerts => Set<MonitoringAlert>();
    public DbSet<MonitoringAlertAction> MonitoringAlertActions => Set<MonitoringAlertAction>();
    public DbSet<MonitoringSimulationRun> MonitoringSimulationRuns => Set<MonitoringSimulationRun>();

    // Identity association (verified worker ↔ camera track).
    public DbSet<RfidReaderMapping> RfidReaderMappings => Set<RfidReaderMapping>();
    public DbSet<RfidReadEvent> RfidReadEvents => Set<RfidReadEvent>();
    public DbSet<WorkerTrackAssociation> WorkerTrackAssociations => Set<WorkerTrackAssociation>();
    public DbSet<IdentityAssociationEvidence> IdentityAssociationEvidence => Set<IdentityAssociationEvidence>();
    public DbSet<IdentityAssociationHistory> IdentityAssociationHistory => Set<IdentityAssociationHistory>();
    public DbSet<DeviceIotConfiguration> DeviceIotConfigurations => Set<DeviceIotConfiguration>();
    public DbSet<MachineMonitoringProfile> MachineMonitoringProfiles => Set<MachineMonitoringProfile>();
    public DbSet<MachineState> MachineStates => Set<MachineState>();
    public DbSet<MachineStateTransition> MachineStateTransitions => Set<MachineStateTransition>();
    public DbSet<MachineTelemetry> MachineTelemetry => Set<MachineTelemetry>();
    public DbSet<MachineTelemetryDay> MachineTelemetryDays => Set<MachineTelemetryDay>();
    public DbSet<ProductionCounterEvent> ProductionCounterEvents => Set<ProductionCounterEvent>();
    public DbSet<ProductionCounterSnapshot> ProductionCounterSnapshots => Set<ProductionCounterSnapshot>();
    public DbSet<ProductionCorrection> ProductionCorrections => Set<ProductionCorrection>();
    public DbSet<QcInspection>        QcInspections        => Set<QcInspection>();
    public DbSet<QcInspectionFinding> QcInspectionFindings => Set<QcInspectionFinding>();
    public DbSet<QcDefectCategory>    QcDefectCategories   => Set<QcDefectCategory>();
    public DbSet<ProductionLine>         ProductionLines         => Set<ProductionLine>();
    public DbSet<ProductionShift>        ProductionShifts        => Set<ProductionShift>();
    public DbSet<ProductionStyle>        ProductionStyles        => Set<ProductionStyle>();
    public DbSet<StyleOperation>         StyleOperations         => Set<StyleOperation>();
    public DbSet<ProductionOrder>        ProductionOrders        => Set<ProductionOrder>();
    public DbSet<ProductionPlan>         ProductionPlans         => Set<ProductionPlan>();
    public DbSet<ProductionPlanChange>   ProductionPlanChanges   => Set<ProductionPlanChange>();
    public DbSet<ProductionOrderStatusChange> ProductionOrderStatusChanges => Set<ProductionOrderStatusChange>();
    public DbSet<ProductionAllocation>   ProductionAllocations   => Set<ProductionAllocation>();
    public DbSet<ProductionAllocationChange> ProductionAllocationChanges => Set<ProductionAllocationChange>();
    public DbSet<LineOutputPoint>        LineOutputPoints        => Set<LineOutputPoint>();
    public DbSet<LineCapacitySetting>    LineCapacitySettings    => Set<LineCapacitySetting>();
    public DbSet<ProductionTarget>       ProductionTargets       => Set<ProductionTarget>();
    public DbSet<ProductionTargetRevision> ProductionTargetRevisions => Set<ProductionTargetRevision>();
    public DbSet<DailyProductionPlan>    DailyProductionPlans    => Set<DailyProductionPlan>();
    public DbSet<DailyPlanItem>          DailyPlanItems          => Set<DailyPlanItem>();
    public DbSet<DailyPlanEvent>         DailyPlanEvents         => Set<DailyPlanEvent>();
    public DbSet<ProductionException>    ProductionExceptions    => Set<ProductionException>();
    public DbSet<ProductionOutputEvent>  ProductionOutputEvents  => Set<ProductionOutputEvent>();
    public DbSet<OperationObservation>   OperationObservations   => Set<OperationObservation>();
    public DbSet<LineLayout>             LineLayouts             => Set<LineLayout>();
    public DbSet<LineLayoutStation>      LineLayoutStations      => Set<LineLayoutStation>();
    public DbSet<LineBalanceProposal>    BalanceProposals        => Set<LineBalanceProposal>();
    public DbSet<MerchOrder>             MerchOrders             => Set<MerchOrder>();
    public DbSet<MerchMilestone>         MerchMilestones         => Set<MerchMilestone>();
    public DbSet<MerchDocument>          MerchDocuments          => Set<MerchDocument>();
    public DbSet<MerchDocumentVersion>   MerchDocumentVersions   => Set<MerchDocumentVersion>();
    public DbSet<MerchDocumentPage>      MerchDocumentPages      => Set<MerchDocumentPage>();
    public DbSet<MerchExtractedField>    MerchExtractedFields    => Set<MerchExtractedField>();
    public DbSet<MerchConflict>          MerchConflicts          => Set<MerchConflict>();

    // Factory documentation automation, notifications, AI usage, store.
    public DbSet<FactoryDocument>        FactoryDocuments        => Set<FactoryDocument>();
    public DbSet<InboxMailbox>           InboxMailboxes          => Set<InboxMailbox>();
    public DbSet<InboxMessage>           InboxMessages           => Set<InboxMessage>();
    public DbSet<InboxAttachment>        InboxAttachments        => Set<InboxAttachment>();

    // Excel AI Analysis.
    public DbSet<ExcelAiSession>         ExcelAiSessions         => Set<ExcelAiSession>();
    public DbSet<ExcelAiMessage>         ExcelAiMessages         => Set<ExcelAiMessage>();
    public DbSet<ExcelAiDataset>         ExcelAiDatasets         => Set<ExcelAiDataset>();
    public DbSet<ExcelAiRun>             ExcelAiRuns             => Set<ExcelAiRun>();
    public DbSet<ExcelAiRunStep>         ExcelAiRunSteps         => Set<ExcelAiRunStep>();
    public DbSet<ExcelAiDecision>        ExcelAiDecisions        => Set<ExcelAiDecision>();
    public DbSet<ExcelAiAction>          ExcelAiActions          => Set<ExcelAiAction>();
    public DbSet<ExcelAiRuleset>         ExcelAiRulesets         => Set<ExcelAiRuleset>();
    public DbSet<ExcelAiTemplate>        ExcelAiTemplates        => Set<ExcelAiTemplate>();
    public DbSet<ExcelAiSettingsRecord>  ExcelAiSettings         => Set<ExcelAiSettingsRecord>();
    public DbSet<FactoryDocumentVersion> FactoryDocumentVersions => Set<FactoryDocumentVersion>();
    public DbSet<FactoryDocumentFile>    FactoryDocumentFiles    => Set<FactoryDocumentFile>();
    public DbSet<FactoryDocumentEvent>   FactoryDocumentEvents   => Set<FactoryDocumentEvent>();
    public DbSet<DocumentTypeSetting>    DocumentTypeSettings    => Set<DocumentTypeSetting>();
    public DbSet<UserNotification>       UserNotifications       => Set<UserNotification>();
    public DbSet<AskConversation>        AskConversations        => Set<AskConversation>();
    public DbSet<AskMessage>             AskMessages             => Set<AskMessage>();
    public DbSet<AiApiUsage>             AiApiUsage              => Set<AiApiUsage>();
    public DbSet<InventoryItem>          InventoryItems          => Set<InventoryItem>();
    public DbSet<StockMovement>          StockMovements          => Set<StockMovement>();
    public DbSet<InventoryRoll>          InventoryRolls          => Set<InventoryRoll>();
    public DbSet<InventoryRollMovement>  InventoryRollMovements  => Set<InventoryRollMovement>();
    public DbSet<DocumentScheduleRun>    DocumentScheduleRuns    => Set<DocumentScheduleRun>();
    public DbSet<FactoryHoliday>         FactoryHolidays         => Set<FactoryHoliday>();

    // Medical & worker healthcare (med_* tables).
    public DbSet<MedicalProfile>              MedicalProfiles              => Set<MedicalProfile>();
    public DbSet<MedicalConsent>              MedicalConsents              => Set<MedicalConsent>();
    public DbSet<MedicalVisit>                MedicalVisits                => Set<MedicalVisit>();
    public DbSet<ClinicalAssessment>          ClinicalAssessments          => Set<ClinicalAssessment>();
    public DbSet<Prescription>                Prescriptions                => Set<Prescription>();
    public DbSet<PrescriptionItem>            PrescriptionItems            => Set<PrescriptionItem>();
    public DbSet<MedicalAppointment>          MedicalAppointments          => Set<MedicalAppointment>();
    public DbSet<EmergencyIncident>           EmergencyIncidents           => Set<EmergencyIncident>();
    public DbSet<EmergencyEvent>              EmergencyEvents              => Set<EmergencyEvent>();
    public DbSet<Medicine>                    Medicines                    => Set<Medicine>();
    public DbSet<MedicineBatch>               MedicineBatches              => Set<MedicineBatch>();
    public DbSet<MedicalStockTransaction>     MedicalStockTransactions     => Set<MedicalStockTransaction>();
    public DbSet<MedicineDispensation>        MedicineDispensations        => Set<MedicineDispensation>();
    public DbSet<HealthCheckupCampaign>       CheckupCampaigns             => Set<HealthCheckupCampaign>();
    public DbSet<HealthCheckupRecord>         CheckupRecords               => Set<HealthCheckupRecord>();
    public DbSet<MedicalFollowUp>             MedicalFollowUps             => Set<MedicalFollowUp>();
    public DbSet<Hospital>                    Hospitals                    => Set<Hospital>();
    public DbSet<HospitalReferral>            HospitalReferrals            => Set<HospitalReferral>();
    public DbSet<MedicalDocument>             MedicalDocuments             => Set<MedicalDocument>();
    public DbSet<MedicalDocumentRevision>     MedicalDocumentRevisions     => Set<MedicalDocumentRevision>();
    public DbSet<HealthAwarenessContent>      AwarenessContent             => Set<HealthAwarenessContent>();
    public DbSet<HealthAwarenessCampaign>     AwarenessCampaigns           => Set<HealthAwarenessCampaign>();
    public DbSet<AwarenessParticipation>      AwarenessParticipation       => Set<AwarenessParticipation>();
    public DbSet<OccupationalHealthIncident>  OccupationalIncidents        => Set<OccupationalHealthIncident>();
    public DbSet<OccupationalCorrectiveAction> CorrectiveActions           => Set<OccupationalCorrectiveAction>();
    public DbSet<HealthcareComplaint>         HealthcareComplaints         => Set<HealthcareComplaint>();
    public DbSet<ComplaintUpdate>             ComplaintUpdates             => Set<ComplaintUpdate>();
    public DbSet<MedicalSettings>             MedicalSettings              => Set<MedicalSettings>();
    public DbSet<MedicalAuditLog>             MedicalAuditLog              => Set<MedicalAuditLog>();

    /// <summary>Source of the numbers in medical references.</summary>
    public const string MedicalReferenceSequence = "medical_ref_seq";

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);
        mb.HasPostgresExtension("vector");
        mb.ApplyConfigurationsFromAssembly(typeof(BunonBrainDbContext).Assembly);
        // Worker IDs (W-001, …) come from this sequence: a value is never handed out twice.
        mb.HasSequence<long>(Configurations.WorkerProfileConfiguration.NumberSequence).StartsAt(1).IncrementsBy(1);
        mb.HasSequence<long>(Configurations.MonitoringAlertConfiguration.NumberSequence).StartsAt(1).IncrementsBy(1);
        mb.HasSequence<long>(Configurations.WorkerTrackAssociationConfiguration.NumberSequence).StartsAt(1).IncrementsBy(1);
        // Medical references (MV-, RX-, EM-, RF-, MD-, OH-, HC-) share one never-reused counter.
        mb.HasSequence<long>(MedicalReferenceSequence).StartsAt(1).IncrementsBy(1);

        // The pgvector column on document_chunks is intentionally mapped as
        // "vector" with no fixed dimension. The dimension lives in the
        // database and is mutated at runtime by StartupColumnDims / Reindex;
        // EF never tries to alter it back to a baked-in width. See
        // DocumentChunkConfiguration for the full rationale.
        void _SuppressUnusedWarning() => _ = _resolver; // resolver kept for future extensions
        _SuppressUnusedWarning();
    }
}
