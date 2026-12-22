namespace WithK.Domain.Cleanup;

/// <summary>
/// Confirmação do usuário para um plano exato. Vale uma vez e só enquanto o plano vale. É a única entrada do executor,
/// e só a tela de revisão pode criá-la: um teste de arquitetura reprova qualquer outro chamador de <see cref="Grant"/>.
/// </summary>
public sealed class RemovalApproval
{
    private int _used;

    private RemovalApproval(RemovalPlan plan) => Plan = plan;

    public RemovalPlan Plan { get; }

    /// <summary>Null se o plano venceu, está vazio ou tem confiança baixa sem a confirmação separada.</summary>
    public static RemovalApproval? Grant(RemovalPlan plan, bool lowConfidenceAccepted, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.IsValidAt(now) && plan.Items.Count > 0 && (lowConfidenceAccepted || !plan.HasLowConfidence)
            ? new RemovalApproval(plan)
            : null;
    }

    /// <summary>Gasta a confirmação. Falso se já foi usada ou venceu.</summary>
    public bool TryUse(DateTimeOffset now) => Interlocked.Exchange(ref _used, 1) == 0 && Plan.IsValidAt(now);
}
