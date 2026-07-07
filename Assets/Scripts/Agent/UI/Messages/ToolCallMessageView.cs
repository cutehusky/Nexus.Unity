using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Nexus.Core.Agent;
using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a tool call message with args, result display,
    /// and optional interactive interrupt controls (approve/deny/input/select).
    /// 
    /// Supports schema-driven editable parameter forms for tool_call interrupts:
    /// when a <see cref="Interrupt.ResponseSchema"/> is provided, the view builds
    /// dynamic input fields (text, number, boolean, enum) from the JSON Schema,
    /// pre-filled with the LLM-generated arguments, allowing the user to review
    /// and edit before approving.
    /// </summary>
    public class ToolCallMessageView : MessageViewBase, IStreamMessageView
    {
        private Label ArgsLabel { get; }
        private readonly Label _resultLabel;
        private readonly VisualElement _interruptContainer;
        private readonly Button _approveButton;
        private readonly Button _denyButton;
        private readonly TextField _inputField;
        private readonly Button _submitButton;
        private readonly Label _interruptPrompt;
        private readonly VisualElement _optionsContainer;
        private readonly VisualElement _inputContainer;

        // ── Schema-driven editable form fields ──
        private readonly VisualElement _schemaFormContainer;
        private readonly Dictionary<string, VisualElement> _schemaFields = new();
        private readonly Button _approveWithEditButton;
        private readonly Button _denyEditButton;
        private readonly Button _cancelEditButton;

        // State
        private Action<bool, string> _onResolved;
        private string _currentToolArgsJson;

        public bool IsStreaming { get; private set; }

        public ToolCallMessageView(string toolCallId, string toolName, bool isStreaming = false)
        {
            IsStreaming = isStreaming;
            Root.AddToClassList("message-assistant");
            Root.name = $"toolcall-{toolCallId}";

            SetupTitle($"Tool: {toolName}", "toolcall-header");

            ArgsLabel = new Label { text = string.Empty };
            ArgsLabel.AddToClassList("toolcall-args");
            Root.Add(ArgsLabel);

            _resultLabel = new Label();
            _resultLabel.AddToClassList("toolcall-result");
            _resultLabel.style.display = DisplayStyle.None;
            Root.Add(_resultLabel);

            // ── Schema-driven editable parameter form (hidden by default) ──
            _schemaFormContainer = new VisualElement();
            _schemaFormContainer.AddToClassList("schema-form-container");
            _schemaFormContainer.style.display = DisplayStyle.None;

            var editHeader = new Label("Edit Parameters:");
            editHeader.AddToClassList("schema-form-header");
            _schemaFormContainer.Add(editHeader);

            // Edit action buttons row
            var editButtonRow = new VisualElement();
            editButtonRow.AddToClassList("interrupt-button-row");

            _approveWithEditButton = new Button { text = "✓ Approve & Execute" };
            _approveWithEditButton.AddToClassList("interrupt-approve-btn");
            editButtonRow.Add(_approveWithEditButton);

            _denyEditButton = new Button { text = "✗ Deny" };
            _denyEditButton.AddToClassList("interrupt-deny-btn");
            editButtonRow.Add(_denyEditButton);

            _cancelEditButton = new Button { text = "Cancel" };
            _cancelEditButton.AddToClassList("interrupt-cancel-btn");
            editButtonRow.Add(_cancelEditButton);

            _schemaFormContainer.Add(editButtonRow);
            Root.Add(_schemaFormContainer);

            // ── Interrupt Controls (hidden by default) ──
            _interruptContainer = new VisualElement();
            _interruptContainer.AddToClassList("interrupt-controls");
            _interruptContainer.style.display = DisplayStyle.None;

            _interruptPrompt = new Label();
            _interruptPrompt.AddToClassList("interrupt-prompt");
            _interruptContainer.Add(_interruptPrompt);

            // Approve / Deny buttons (for confirmation interrupts)
            var buttonRow = new VisualElement();
            buttonRow.AddToClassList("interrupt-button-row");

            _approveButton = new Button { text = "✓ Approve" };
            _approveButton.AddToClassList("interrupt-approve-btn");
            buttonRow.Add(_approveButton);

            _denyButton = new Button { text = "✗ Deny" };
            _denyButton.AddToClassList("interrupt-deny-btn");
            buttonRow.Add(_denyButton);

            _interruptContainer.Add(buttonRow);

            // Option buttons container (for select_option interrupts)
            _optionsContainer = new VisualElement();
            _optionsContainer.AddToClassList("interrupt-options");
            _optionsContainer.style.display = DisplayStyle.None;
            _interruptContainer.Add(_optionsContainer);

            // Input field + Submit (for input_required interrupts)
            _inputContainer = new VisualElement();
            _inputContainer.AddToClassList("interrupt-input-container");
            _inputContainer.style.display = DisplayStyle.None;

            _inputField = new TextField { multiline = false };
            _inputField.AddToClassList("interrupt-input");
            _inputContainer.Add(_inputField);

            _submitButton = new Button { text = "Submit" };
            _submitButton.AddToClassList("interrupt-submit-btn");
            _inputContainer.Add(_submitButton);

            _interruptContainer.Add(_inputContainer);

            Root.Add(_interruptContainer);
        }

        public void AppendArgs(string delta) => ArgsLabel.text += delta;
        public void SetArgs(string text) => ArgsLabel.text = text;
        public void FinishStreaming() => IsStreaming = false;

        public void SetResult(string result)
        {
            _resultLabel.text = $"→ {result}";
            _resultLabel.style.display = DisplayStyle.Flex;
        }

        // ── Interrupt UI ──

        /// <summary>
        /// Shows interactive interrupt controls on this tool call entry.
        /// For "confirmation" reason: shows Approve/Deny buttons.
        /// For "select_option" reason: shows clickable option buttons.
        /// For "tool_call" reason with a response schema: shows editable parameter form.
        /// For other reasons ("input_required"): shows input field + Submit.
        /// </summary>
        /// <param name="reason">Interrupt reason from <see cref="InterruptReasons"/>.</param>
        /// <param name="message">Optional prompt message to display.</param>
        /// <param name="options">Optional list of options for selection mode.</param>
        /// <param name="onResolved">Callback invoked with (approved, inputText) when user responds.</param>
        /// <param name="responseSchema">
        /// Optional JSON Schema describing expected parameter structure.
        /// When provided for "tool_call" interrupts, builds editable form fields.
        /// </param>
        /// <param name="currentArgsJson">
        /// The current LLM-generated arguments as a JSON string.
        /// Used to pre-fill form fields when responseSchema is provided.
        /// </param>
        public void ShowInterruptControls(
            string reason,
            string message,
            string[] options,
            Action<bool, string> onResolved,
            IReadOnlyDictionary<string, object> responseSchema = null,
            string currentArgsJson = null)
        {
            _onResolved = onResolved;
            _currentToolArgsJson = currentArgsJson;

            // For tool_call interrupts with a response schema, show editable parameter form
            if (reason == InterruptReasons.ToolCall)
            {
                ShowEditableSchemaForm(responseSchema, currentArgsJson);
                return;
            }

            // Fall back to standard interrupt controls
            _interruptContainer.style.display = DisplayStyle.Flex;

            if (!string.IsNullOrEmpty(message))
                _interruptPrompt.text = message;
            else
                _interruptPrompt.text = reason switch
                {
                    InterruptReasons.Confirmation => "Approve this action?",
                    InterruptReasons.Selection => "Select an option:",
                    InterruptReasons.ToolCall => "Provide input for this tool call:",
                    InterruptReasons.LocalToolCall => "Provide input for this tool call:",
                    InterruptReasons.InputRequired => "Input required:",
                    _ => $"Interrupt: {reason}"
                };

            if (reason == InterruptReasons.Confirmation)
            {
                ShowApproveDeny(onResolved);
            }
            else if (reason == InterruptReasons.Selection && options is { Length: > 0 })
            {
                ShowOptionButtons(options, onResolved);
            }
            else
            {
                ShowInputField(onResolved);
            }
        }

        // ── Schema-Driven Editable Parameter Form ──

        /// <summary>
        /// Builds and shows editable form fields from a JSON Schema and pre-fills
        /// them with the current LLM-generated argument values.
        /// </summary>
        private void ShowEditableSchemaForm(IReadOnlyDictionary<string, object> schema, string currentArgsJson)
        {
            if (schema == null)
            {
                throw new ArgumentNullException(nameof(schema), "Response schema is required for editable parameter form.");
            }
            
            HideInterruptControls();
            _schemaFormContainer.style.display = DisplayStyle.Flex;
            _schemaFields.Clear();

            // Remove existing dynamic fields (keep header and button row)
            var childrenToRemove = _schemaFormContainer.Children()
                .Where(child => child.ClassListContains("schema-field"))
                .ToList();
            foreach (var child in childrenToRemove)
                _schemaFormContainer.Remove(child);

            // Parse current args to pre-fill values
            Dictionary<string, JsonElement> currentValues = null;
            if (!string.IsNullOrEmpty(currentArgsJson))
            {
                try
                {
                    currentValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(currentArgsJson);
                }
                catch { /* ignore parse errors */ }
            }

            // Extract properties from schema
            if (schema.TryGetValue("properties", out var propertiesObj) && propertiesObj is IReadOnlyDictionary<string, object> properties)
            {
                foreach (var kvp in properties)
                {
                    var propName = kvp.Key;
                    var propSchema = kvp.Value;

                    if (propSchema is IReadOnlyDictionary<string, object> propDef)
                    {
                        var field = BuildSchemaField(propName, propDef, currentValues);
                        if (field != null)
                        {
                            field.AddToClassList("schema-field");
                            _schemaFormContainer.Insert(_schemaFormContainer.childCount - 1, field);
                            _schemaFields[propName] = field;
                        }
                    }
                }
            }

            // Wire up approve button to collect form values and serialize as JSON
            _approveWithEditButton.clicked -= OnApproveWithEdit;
            _approveWithEditButton.clicked += OnApproveWithEdit;

            _denyEditButton.clicked -= OnDenyEdit;
            _denyEditButton.clicked += OnDenyEdit;

            _cancelEditButton.clicked -= OnCancelEdit;
            _cancelEditButton.clicked += OnCancelEdit;
        }

        private void OnApproveWithEdit()
        {
            var editedJson = CollectFormValuesAsJson();
            HideSchemaForm();
            _onResolved?.Invoke(true, editedJson);
        }

        private void OnDenyEdit()
        {
            HideSchemaForm();
            _onResolved?.Invoke(false, "denied");
        }

        private void OnCancelEdit()
        {
            HideSchemaForm();
            _interruptContainer.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// Creates a single form field (label + input) based on the JSON Schema property definition.
        /// Supports: string, number, integer, boolean, and enum (string with enum values).
        /// </summary>
        private static VisualElement BuildSchemaField(
            string propName,
            IReadOnlyDictionary<string, object> propDef,
            Dictionary<string, JsonElement> currentValues)
        {
            var type = propDef.TryGetValue("type", out var typeObj) ? typeObj?.ToString() ?? "string" : "string";
            var description = propDef.TryGetValue("description", out var descObj) ? descObj?.ToString() ?? string.Empty : string.Empty;
            var isRequired = false; // required is tracked at schema root level, optional here

            // Get current value if available
            string currentValue = null;
            if (currentValues != null && currentValues.TryGetValue(propName, out var element))
            {
                currentValue = element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Number => element.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Object => element.GetRawText(),
                    JsonValueKind.Array => element.GetRawText(),
                    _ => element.GetRawText()
                };
            }

            var fieldContainer = new VisualElement();
            fieldContainer.AddToClassList("schema-field-container");

            // Label with description tooltip
            var label = new Label(ToDisplayName(propName));
            label.AddToClassList("schema-field-label");
            if (!string.IsNullOrEmpty(description))
                label.tooltip = description;
            fieldContainer.Add(label);

            // Check for enum values (stored as array in schema)
            bool hasEnum = propDef.TryGetValue("enum", out var enumObj) &&
                           enumObj is System.Collections.IList { Count: > 0 } ;
            
            if (hasEnum)
            {
                var enumList = (System.Collections.IList) enumObj;
                // Dropdown for enum types
                var dropdown = new DropdownField(enumList.Cast<object>().Select(e => e?.ToString() ?? string.Empty).ToList(), 0);
                dropdown.AddToClassList("schema-field-input");
                dropdown.AddToClassList("schema-field-dropdown");

                // Set current value if it matches an option
                if (currentValue != null)
                {
                    var options = dropdown.choices;
                    var idx = options.IndexOf(currentValue);
                    if (idx >= 0)
                        dropdown.index = idx;
                }

                if (!string.IsNullOrEmpty(description))
                    dropdown.tooltip = description;

                dropdown.userData = propName;
                fieldContainer.Add(dropdown);
            }
            else
            {
                switch (type)
                {
                    case "string":
                    {
                        var textField = new TextField { multiline = false, value = currentValue ?? string.Empty };
                        textField.AddToClassList("schema-field-input");
                        textField.AddToClassList("schema-field-text");
                        if (!string.IsNullOrEmpty(description))
                            textField.tooltip = description;
                        textField.userData = propName;
                        fieldContainer.Add(textField);
                        break;
                    }
                    case "integer":
                    {
                        var intField = new IntegerField { value = TryParseInt(currentValue) };
                        intField.AddToClassList("schema-field-input");
                        intField.AddToClassList("schema-field-integer");
                        if (!string.IsNullOrEmpty(description))
                            intField.tooltip = description;
                        intField.userData = propName;
                        fieldContainer.Add(intField);
                        break;
                    }
                    case "number":
                    {
                        var floatField = new FloatField { value = TryParseFloat(currentValue) };
                        floatField.AddToClassList("schema-field-input");
                        floatField.AddToClassList("schema-field-number");
                        if (!string.IsNullOrEmpty(description))
                            floatField.tooltip = description;
                        floatField.userData = propName;
                        fieldContainer.Add(floatField);
                        break;
                    }
                    case "boolean":
                    {
                        var toggle = new Toggle { value = currentValue == "true" };
                        toggle.AddToClassList("schema-field-input");
                        toggle.AddToClassList("schema-field-toggle");
                        if (!string.IsNullOrEmpty(description))
                            toggle.tooltip = description;
                        toggle.userData = propName;
                        fieldContainer.Add(toggle);
                        break;
                    }
                    default:
                    {
                        // Fallback to text field for unknown types
                        var textField = new TextField { multiline = false, value = currentValue ?? string.Empty };
                        textField.AddToClassList("schema-field-input");
                        textField.AddToClassList("schema-field-text");
                        textField.tooltip = $"Type: {type}";
                        textField.userData = propName;
                        fieldContainer.Add(textField);
                        break;
                    }
                }
            }

            return fieldContainer;
        }

        /// <summary>
        /// Collects values from all schema form fields and serializes them as a JSON string.
        /// </summary>
        private string CollectFormValuesAsJson()
        {
            var dict = new Dictionary<string, object>();

            foreach (var kvp in _schemaFields)
            {
                var propName = kvp.Key;
                var field = kvp.Value;

                var input = field.Q<VisualElement>(className: "schema-field-input");
                if (input == null) continue;

                object value = input switch
                {
                    TextField tf => tf.value,
                    IntegerField intF => intF.value,
                    FloatField floatF => floatF.value,
                    Toggle toggle => toggle.value,
                    DropdownField dropdown => dropdown.value,
                    _ => null
                };

                if (value != null)
                {
                    // Preserve the correct type for JSON serialization
                    if (input is IntegerField)
                        dict[propName] = (IntegerField)input;
                    else if (input is FloatField f)
                        dict[propName] = (double)f.value; // JSON number
                    else if (input is Toggle t)
                        dict[propName] = t.value;
                    else if (input is TextField tf)
                        dict[propName] = tf.value;
                    else if (input is DropdownField dd)
                        dict[propName] = dd.value;
                }
            }

            try
            {
                return JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = false });
            }
            catch
            {
                return _currentToolArgsJson ?? "{}";
            }
        }

        // ── Standard Interrupt Modes ──

        private void ShowApproveDeny(Action<bool, string> onResolved)
        {
            HideAllModes();
            _approveButton.style.display = DisplayStyle.Flex;
            _denyButton.style.display = DisplayStyle.Flex;

            _approveButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(true, "approved");
            };
            _denyButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(false, "denied");
            };
        }

        private void ShowOptionButtons(string[] options, Action<bool, string> onResolved)
        {
            HideAllModes();
            _optionsContainer.style.display = DisplayStyle.Flex;

            _optionsContainer.Clear();
            foreach (var option in options)
            {
                var btn = new Button { text = option };
                btn.AddToClassList("interrupt-option-btn");
                var capturedOption = option;
                btn.clicked += () =>
                {
                    HideInterruptControls();
                    onResolved(true, capturedOption);
                };
                _optionsContainer.Add(btn);
            }
        }

        private void ShowInputField(Action<bool, string> onResolved)
        {
            HideAllModes();
            _inputContainer.style.display = DisplayStyle.Flex;

            _submitButton.clicked += () =>
            {
                var input = _inputField.value?.Trim() ?? string.Empty;
                HideInterruptControls();
                onResolved(!string.IsNullOrEmpty(input), input);
            };
        }

        private void HideAllModes()
        {
            _approveButton.style.display = DisplayStyle.None;
            _denyButton.style.display = DisplayStyle.None;
            _optionsContainer.style.display = DisplayStyle.None;
            _inputContainer.style.display = DisplayStyle.None;
        }

        private void HideInterruptControls()
        {
            HideAllModes();
            _interruptContainer.style.display = DisplayStyle.None;
        }

        private void HideSchemaForm()
        {
            _schemaFormContainer.style.display = DisplayStyle.None;
        }

        // ── Utility Helpers ──

        private static int TryParseInt(string value)
        {
            if (value == null) return 0;
            // Remove trailing ".0" if present (e.g., "5.0" -> "5")
            if (value.EndsWith(".0"))
                value = value[..^2];
            return int.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var result) ? result : 0;
        }

        private static float TryParseFloat(string value)
        {
            if (value == null) return 0f;
            return float.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var result) ? result : 0f;
        }

        private static string ToDisplayName(string camelCase)
        {
            if (string.IsNullOrEmpty(camelCase)) return camelCase;
            // Convert camelCase to display name: "emotionType" -> "Emotion Type"
            var result = new System.Text.StringBuilder(camelCase.Length + 2);
            result.Append(char.ToUpperInvariant(camelCase[0]));
            for (int i = 1; i < camelCase.Length; i++)
            {
                if (char.IsUpper(camelCase[i]))
                    result.Append(' ');
                result.Append(camelCase[i]);
            }
            return result.ToString();
        }
    }
}
