using FinLab.Core;

namespace FinLab.Api;

internal static class PlanningEndpoints
{
    internal static void Map(WebApplication app,SemaphoreSlim gate)
    {
        app.MapGet("/api/finance/year",(int year,PlanningStore store)=>
        {
            try{return Results.Ok(store.Year(year));}catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
        });
        app.MapGet("/api/finance/budgets",(string month,PlanningStore store)=>
        {
            try{return Results.Ok(store.Budgets(month));}catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
        });
        app.MapPost("/api/finance/budgets",async (HttpRequest request,PlanningStore store,CancellationToken ct)=>
        {
            if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a budget request."});
            if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
            try{var input=await request.ReadFromJsonAsync<BudgetRequest>(cancellationToken:ct);if(input is null)return Results.BadRequest(new{error="Choose a category, month and budget."});store.SetBudget(input);return Results.NoContent();}
            catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}catch(Exception){return Results.BadRequest(new{error="Budget was not saved."});}finally{gate.Release();}
        });
        app.MapDelete("/api/finance/budgets",async (string month,string categoryId,PlanningStore store,CancellationToken ct)=>
        {
            if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
            try{return store.DeleteBudget(month,categoryId)?Results.NoContent():Results.NotFound(new{error="Budget not found."});}
            catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}finally{gate.Release();}
        });
    }
}
