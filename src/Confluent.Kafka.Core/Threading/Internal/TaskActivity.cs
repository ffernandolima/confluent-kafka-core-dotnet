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

        /// <summary>
        /// Runs <paramref name="function"/> and tracks the activity it reports through its argument.
        /// The activity is handed over as soon as it starts, so it is still known when the task faults
        /// and whoever handles the failure can set its status and end it.
        /// </summary>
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
