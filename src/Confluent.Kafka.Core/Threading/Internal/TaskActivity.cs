using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.Threading.Internal
{
    internal sealed class TaskActivity
    {
        public Task ExecutingTask { get; private set; }
        public Activity TraceActivity { get; private set; }

        public TaskActivity(Task executingTask, Activity traceActivity = null)
        {
            ExecutingTask = executingTask ?? throw new ArgumentNullException(nameof(executingTask));
            TraceActivity = traceActivity;
        }

        private TaskActivity()
        { }

        public static TaskActivity Run(Func<Action<Activity>, Task> function)
        {
            if (function is null)
            {
                throw new ArgumentNullException(nameof(function));
            }

            var taskActivity = new TaskActivity();

            taskActivity.ExecutingTask = Task.Run(
                () => function.Invoke(traceActivity => taskActivity.TraceActivity = traceActivity));

            taskActivity.ExecutingTask.ContinueWith(
                _ => taskActivity.TraceActivity?.SetEndTime(DateTime.UtcNow),
                TaskContinuationOptions.ExecuteSynchronously);

            return taskActivity;
        }
    }
}
