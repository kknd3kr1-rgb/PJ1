namespace PJ1.Core;

/// <summary>다른 스레드에서 만드는 이동 명령용 흐름장과, 그것을 붙일 틱·받을 유닛.</summary>
internal sealed class FlowRequest(Task<FlowField> task, int applyTick)
{
    public Task<FlowField> Task { get; } = task;
    public int ApplyTick { get; } = applyTick;
    public List<Unit> Units { get; } = new();

    /// <summary>정해진 틱이 지나 유닛들에게 붙였는지.</summary>
    public bool Applied { get; set; }
}
