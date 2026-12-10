using System.Reflection;
using CloudScope.Rendering;

// These controller checks exercise document state without creating a graphics context.
public class HeadlessRenderBackend : DispatchProxy
{
    public static IRenderBackend Create() => Create<IRenderBackend, HeadlessRenderBackend>();

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Type type = method!.ReturnType;
        if (type == typeof(SelectionGizmoRenderers))
            return new SelectionGizmoRenderers(Create<IBoxSelectionGizmoRenderer, HeadlessRenderBackend>(),
                Create<ISelectionGizmoRenderer, HeadlessRenderBackend>(), Create<ISelectionGizmoRenderer, HeadlessRenderBackend>());
        if (type.IsInterface) return Create(type, typeof(HeadlessRenderBackend));
        return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
    }
}
