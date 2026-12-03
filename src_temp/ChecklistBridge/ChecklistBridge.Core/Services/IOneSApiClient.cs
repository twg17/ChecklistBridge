using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Core.Services;

public interface IOneSApiClient
{
    // Шаблоны чек-листов (GET, POST, PUT, DELETE)
    Task<List<ChecklistTemplate>> GetChecklistTemplatesAsync(CancellationToken cancellationToken = default);
    Task<ChecklistTemplate> GetChecklistTemplateAsync(string id, CancellationToken cancellationToken = default);
    Task<ChecklistTemplate> CreateChecklistTemplateAsync(CreateChecklistRequest request, CancellationToken cancellationToken = default);
    Task<ChecklistTemplate> UpdateChecklistTemplateAsync(string id, UpdateChecklistRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteChecklistTemplateAsync(string id, CancellationToken cancellationToken = default);

    // Задачи выполнения чек-листов (GET, POST, UPDATE)
    Task<List<ChecklistTask>> GetTasksAsync(CancellationToken cancellationToken = default);
    Task<ChecklistTask> GetTaskAsync(string id, CancellationToken cancellationToken = default);
    Task<ChecklistTask> CreateTaskAsync(CreateTaskRequest request, CancellationToken cancellationToken = default);
    Task<bool> UpdateTaskAsync(string id, UpdateTaskRequest request, CancellationToken cancellationToken = default);
}
