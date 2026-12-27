using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Locus.Core
{
    public enum Status { Todo, Doing, Done, Backlog }

    public enum Priority { None, High, Urgent }

    /// <summary>One small step inside a task.</summary>
    [DataContract]
    public sealed class Step
    {
        [DataMember(Name = "text", Order = 0)] public string Text { get; set; }
        [DataMember(Name = "done", Order = 1, EmitDefaultValue = false)] public bool IsDone { get; set; }
    }

    [DataContract]
    public sealed class Project
    {
        [DataMember(Name = "id", Order = 0)] public string Id { get; set; }
        [DataMember(Name = "name", Order = 1)] public string Name { get; set; }
        [DataMember(Name = "color", Order = 2)] public string Color { get; set; }
        [DataMember(Name = "collapsed", Order = 3, EmitDefaultValue = false)] public bool Collapsed { get; set; }
        [DataMember(Name = "archived", Order = 4, EmitDefaultValue = false)] public bool Archived { get; set; }
        [DataMember(Name = "createdAt", Order = 5)] public DateTime CreatedAt { get; set; }

        /// <summary>When one of its tasks last changed. Puts recent projects first in suggestions.</summary>
        [DataMember(Name = "lastUsedAt", Order = 6)] public DateTime LastUsedAt { get; set; }

        [DataMember(Name = "pinned", Order = 7, EmitDefaultValue = false)] public bool Pinned { get; set; }
        [DataMember(Name = "notes", Order = 8, EmitDefaultValue = false)] public string Notes { get; set; }

        /// <summary>Web addresses, folders and files. Null when there are none.</summary>
        [DataMember(Name = "links", Order = 9, EmitDefaultValue = false)] public List<string> Links { get; set; }
    }

    [DataContract]
    public sealed class TaskItem
    {
        [DataMember(Name = "id", Order = 0)] public string Id { get; set; }
        [DataMember(Name = "title", Order = 1)] public string Title { get; set; }
        [DataMember(Name = "notes", Order = 2, EmitDefaultValue = false)] public string Notes { get; set; }

        /// <summary>Null means "No project".</summary>
        [DataMember(Name = "projectId", Order = 3, EmitDefaultValue = false)] public string ProjectId { get; set; }

        [DataMember(Name = "tags", Order = 4)] public List<string> Tags { get; set; }
        public Status Status { get; set; }
        [DataMember(Name = "createdAt", Order = 6)] public DateTime CreatedAt { get; set; }
        [DataMember(Name = "completedAt", Order = 7, EmitDefaultValue = false)] public DateTime? CompletedAt { get; set; }

        public Priority Priority { get; set; }

        /// <summary>Null when there are none, as with the images.</summary>
        [DataMember(Name = "steps", Order = 9, EmitDefaultValue = false)] public List<Step> Steps { get; set; }

        /// <summary>File names in the images folder.</summary>
        [DataMember(Name = "images", Order = 10, EmitDefaultValue = false)] public List<string> Images { get; set; }

        [DataMember(Name = "priority", Order = 8, EmitDefaultValue = false)]
        private string PriorityText
        {
            get { return Priority == Priority.None ? null : Priority.ToString().ToLowerInvariant(); }
            set { Priority = value == "urgent" ? Priority.Urgent : value == "high" ? Priority.High : Priority.None; }
        }

        // The serializer writes enums as numbers; words keep the file readable.
        [DataMember(Name = "status", Order = 5)]
        private string StatusText
        {
            get { return Status.ToString().ToLowerInvariant(); }
            set
            {
                switch (value)
                {
                    case "todo": Status = Status.Todo; break;
                    case "doing": Status = Status.Doing; break;
                    case "done": Status = Status.Done; break;
                    case "backlog": Status = Status.Backlog; break;
                    default: throw new SerializationException("Unknown task status: " + value);
                }
            }
        }
    }

    /// <summary>The whole data file. List order is display order, for projects and for tasks.</summary>
    [DataContract]
    public sealed class Document
    {
        /// <summary>Version 2 added the backlog, priorities, steps, images, pins, notes and links.</summary>
        public const int CurrentVersion = 2;

        [DataMember(Name = "version", Order = 0)] public int Version { get; set; }
        [DataMember(Name = "projects", Order = 1)] public List<Project> Projects { get; set; }
        [DataMember(Name = "tasks", Order = 2)] public List<TaskItem> Tasks { get; set; }

        public Document()
        {
            Version = CurrentVersion;
            Projects = new List<Project>();
            Tasks = new List<TaskItem>();
        }
    }
}
