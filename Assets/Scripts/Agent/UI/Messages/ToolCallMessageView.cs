using System;
using System.Collections;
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
    /// dynamic input fields (text, number, boolean, enum, nested objects, arrays)
    /// from the JSON Schema, pre-filled with the LLM-generated arguments,
    /// allowing the user to review and edit before approving.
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
        private readonly Button _inputDenyButton;
        private readonly Button _optionsDenyButton;
        private readonly Label _interruptPrompt;
        private readonly VisualElement _optionsContainer;
        private readonly VisualElement _inputContainer;

        // ── Schema-driven editable form fields ──
        private readonly VisualElement _schemaFormContainer;
        private readonly VisualElement _schemaFieldsRoot; // dynamic fields go here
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

            _schemaFieldsRoot = new VisualElement();
            _schemaFieldsRoot.AddToClassList("schema-fields-root");
            _schemaFormContainer.Add(_schemaFieldsRoot);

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

            var buttonRow = new VisualElement();
            buttonRow.AddToClassList("interrupt-button-row");

            _approveButton = new Button { text = "✓ Approve" };
            _approveButton.AddToClassList("interrupt-approve-btn");
            buttonRow.Add(_approveButton);

            _denyButton = new Button { text = "✗ Deny" };
            _denyButton.AddToClassList("interrupt-deny-btn");
            buttonRow.Add(_denyButton);

            _interruptContainer.Add(buttonRow);

            _optionsContainer = new VisualElement();
            _optionsContainer.AddToClassList("interrupt-options");
            _optionsContainer.style.display = DisplayStyle.None;
            _interruptContainer.Add(_optionsContainer);

            _optionsDenyButton = new Button { text = "✗ Deny" };
            _optionsDenyButton.AddToClassList("interrupt-deny-btn");
            _optionsDenyButton.style.display = DisplayStyle.None;
            _interruptContainer.Add(_optionsDenyButton);

            _inputContainer = new VisualElement();
            _inputContainer.AddToClassList("interrupt-input-container");
            _inputContainer.style.display = DisplayStyle.None;

            _inputField = new TextField { multiline = false };
            _inputField.AddToClassList("interrupt-input");
            _inputContainer.Add(_inputField);

            _submitButton = new Button { text = "Submit" };
            _submitButton.AddToClassList("interrupt-submit-btn");
            _inputContainer.Add(_submitButton);

            _inputDenyButton = new Button { text = "✗ Deny" };
            _inputDenyButton.AddToClassList("interrupt-deny-btn");
            _inputContainer.Add(_inputDenyButton);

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

            if (reason == InterruptReasons.ToolCall)
            {
                ShowEditableSchemaForm(responseSchema, currentArgsJson);
                return;
            }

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

            switch (reason)
            {
                case InterruptReasons.InputRequired:
                    ShowInputField(onResolved);
                    break;
                case InterruptReasons.Selection when options is { Length: > 0 }:
                    ShowOptionButtons(options, onResolved);
                    break;
                default:
                    ShowApproveDeny(onResolved);
                    break;
            }
        }

        // ── Schema-Driven Editable Parameter Form ──

        private void ShowEditableSchemaForm(IReadOnlyDictionary<string, object> schema, string currentArgsJson)
        {
            HideInterruptControls();
            _schemaFormContainer.style.display = DisplayStyle.Flex;
            _schemaFieldsRoot.Clear();

            // Parse current args to pre-fill values
            Dictionary<string, JsonElement> currentValues = null;
            if (!string.IsNullOrEmpty(currentArgsJson))
            {
                try
                {
                    currentValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(currentArgsJson);
                }
                catch { }
            }

            // Extract properties from schema and build fields
            if (schema.TryGetValue("properties", out var propertiesObj) &&
                propertiesObj is IReadOnlyDictionary<string, object> properties)
            {
                foreach (var kvp in properties)
                {
                    if (kvp.Value is IReadOnlyDictionary<string, object> propDef)
                    {
                        var field = BuildSchemaField(kvp.Key, propDef, currentValues);
                        if (field != null)
                            _schemaFieldsRoot.Add(field);
                    }
                }
            }

            // Wire up buttons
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

        // ── Recursive Schema Field Builder ──

        /// <summary>
        /// Recursively builds a form field from a JSON Schema property definition.
        /// Supports: string, integer, number, boolean, enum, object (nested), array.
        /// </summary>
        private static VisualElement BuildSchemaField(
            string propName,
            IReadOnlyDictionary<string, object> propDef,
            Dictionary<string, JsonElement> currentValues)
        {
            var type = propDef.TryGetValue("type", out var typeObj) ? typeObj?.ToString() ?? "string" : "string";
            var description = propDef.TryGetValue("description", out var descObj) ? descObj?.ToString() ?? string.Empty : string.Empty;
            var isRequired = false; // tracked at schema root level, optional here

            // Get current value if available
            JsonElement? currentElem = null;
            if (currentValues != null && currentValues.TryGetValue(propName, out var element))
                currentElem = element;

            // Check for enum values
            var hasEnum = propDef.TryGetValue("enum", out var enumObj) &&
                          enumObj is IList { Count: > 0 };
            var enumList = hasEnum ? (IList)propDef["enum"] : null;

            // Build the top-level container
            var fieldContainer = new VisualElement();
            fieldContainer.AddToClassList("schema-field");
            fieldContainer.userData = propName;

            switch (type)
            {
                case "object":
                    BuildObjectField(fieldContainer, propName, propDef, currentElem, description);
                    break;
                case "array":
                    BuildArrayField(fieldContainer, propName, propDef, currentElem, description);
                    break;
                default:
                    BuildPrimitiveField(fieldContainer, propName, type, description, hasEnum, enumList, currentElem);
                    break;
            }

            return fieldContainer;
        }

        private static void BuildObjectField(
            VisualElement container,
            string propName,
            IReadOnlyDictionary<string, object> propDef,
            JsonElement? currentElem,
            string description)
        {
            container.AddToClassList("schema-field-object");

            var foldout = new Foldout { text = ToDisplayName(propName), value = false };
            foldout.AddToClassList("schema-field-foldout");
            container.Add(foldout);

            if (!string.IsNullOrEmpty(description))
            {
                var desc = new Label(description);
                desc.AddToClassList("schema-field-description");
                foldout.Add(desc);
            }

            // Parse nested values
            Dictionary<string, JsonElement> nestedValues = null;
            if (currentElem.HasValue && currentElem.Value.ValueKind == JsonValueKind.Object)
            {
                try
                {
                    nestedValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(currentElem.Value.GetRawText());
                }
                catch { }
            }

            if (propDef.TryGetValue("properties", out var subPropsObj) &&
                subPropsObj is IReadOnlyDictionary<string, object> subProps)
            {
                foreach (var subKvp in subProps)
                {
                    if (subKvp.Value is IReadOnlyDictionary<string, object> subPropDef)
                    {
                        var subField = BuildSchemaField(subKvp.Key, subPropDef, nestedValues);
                        if (subField != null)
                            foldout.Add(subField);
                    }
                }
            }
        }

        private static void BuildArrayField(
            VisualElement container,
            string propName,
            IReadOnlyDictionary<string, object> propDef,
            JsonElement? currentElem,
            string description)
        {
            container.AddToClassList("schema-field-array");

            var header = new VisualElement();
            header.AddToClassList("schema-array-header");

            var label = new Label(ToDisplayName(propName));
            label.AddToClassList("schema-field-label");
            if (!string.IsNullOrEmpty(description))
                label.tooltip = description;
            header.Add(label);

            var addBtn = new Button { text = "+ Add" };
            addBtn.AddToClassList("schema-array-add-btn");
            header.Add(addBtn);

            container.Add(header);

            var listContainer = new VisualElement();
            listContainer.AddToClassList("schema-array-items");
            container.Add(listContainer);

            // Extract item schema
            IReadOnlyDictionary<string, object> itemsSchema = null;
            if (propDef.TryGetValue("items", out var itemsObj) &&
                itemsObj is IReadOnlyDictionary<string, object> itemsDict)
            {
                itemsSchema = itemsDict;
            }

            string itemType = "string";
            if (itemsSchema != null)
                itemType = itemsSchema.TryGetValue("type", out var it) ? it?.ToString() ?? "string" : "string";

            bool itemHasEnum = itemsSchema != null &&
                               itemsSchema.TryGetValue("enum", out var itemEnumObj) &&
                               itemEnumObj is IList itemEnumList &&
                               itemEnumList.Count > 0;
            IList itemEnumValues = itemHasEnum ? (IList)itemsSchema["enum"] : null;

            // Parse existing array values
            List<JsonElement> arrayItems = null;
            if (currentElem.HasValue && currentElem.Value.ValueKind == JsonValueKind.Array)
            {
                arrayItems = currentElem.Value.EnumerateArray().ToList();
            }

            // Populate existing items
            if (arrayItems != null)
            {
                foreach (var item in arrayItems)
                {
                    var itemContainer = BuildArrayItem(listContainer, itemsSchema, itemType, itemEnumValues, item, container);
                    listContainer.Add(itemContainer);
                }
            }

            // Wire add button
            addBtn.clicked += () =>
            {
                var newItem = BuildArrayItem(listContainer, itemsSchema, itemType, itemEnumValues, null, container);
                listContainer.Add(newItem);
            };
        }

        private static VisualElement BuildArrayItem(
            VisualElement listContainer,
            IReadOnlyDictionary<string, object> itemsSchema,
            string itemType,
            IList itemEnumValues,
            JsonElement? itemValue,
            VisualElement arrayContainer)
        {
            var itemContainer = new VisualElement();
            itemContainer.AddToClassList("schema-field-array-item");

            var itemRow = new VisualElement();
            itemRow.AddToClassList("schema-array-item-row");

            bool isObjectItem = itemType == "object" && itemsSchema != null;

            if (isObjectItem)
            {
                // For array of objects, build nested object fields inline
                var nestedContainer = new VisualElement();
                nestedContainer.AddToClassList("schema-field-object");
                itemRow.Add(nestedContainer);

                Dictionary<string, JsonElement> nestedValues = null;
                if (itemValue.HasValue && itemValue.Value.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        nestedValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(itemValue.Value.GetRawText());
                    }
                    catch { }
                }

                if (itemsSchema.TryGetValue("properties", out var subPropsObj) &&
                    subPropsObj is IReadOnlyDictionary<string, object> subProps)
                {
                    foreach (var subKvp in subProps)
                    {
                        if (subKvp.Value is IReadOnlyDictionary<string, object> subPropDef)
                        {
                            var subField = BuildSchemaField(subKvp.Key, subPropDef, nestedValues);
                            if (subField != null)
                                nestedContainer.Add(subField);
                        }
                    }
                }
            }
            else
            {
                var input = BuildPrimitiveInput(itemType, GetJsonElementStringValue(itemValue), itemEnumValues, null);
                if (input != null)
                {
                    input.AddToClassList("schema-field-input");
                    itemRow.Add(input);
                }
            }

            var removeBtn = new Button { text = "✕" };
            removeBtn.AddToClassList("schema-array-remove-btn");
            removeBtn.clicked += () =>
            {
                listContainer.Remove(itemContainer);
            };
            itemRow.Add(removeBtn);

            itemContainer.Add(itemRow);
            return itemContainer;
        }

        private static void BuildPrimitiveField(
            VisualElement container,
            string propName,
            string type,
            string description,
            bool hasEnum,
            IList enumList,
            JsonElement? currentElem)
        {
            container.AddToClassList("schema-field-primitive");

            string currentValue = GetJsonElementStringValue(currentElem);

            // Label
            var label = new Label(ToDisplayName(propName));
            label.AddToClassList("schema-field-label");
            if (!string.IsNullOrEmpty(description))
                label.tooltip = description;
            container.Add(label);

            if (hasEnum && enumList != null)
            {
                var dropdown = new DropdownField(
                    enumList.Cast<object>().Select(e => e?.ToString() ?? string.Empty).ToList(), 0);
                dropdown.AddToClassList("schema-field-input");
                dropdown.AddToClassList("schema-field-dropdown");

                if (currentValue != null)
                {
                    var idx = dropdown.choices.IndexOf(currentValue);
                    if (idx >= 0) dropdown.index = idx;
                }
                container.Add(dropdown);
            }
            else
            {
                var input = BuildPrimitiveInput(type, currentValue, null, description);
                if (input != null)
                {
                    input.AddToClassList("schema-field-input");
                    container.Add(input);
                }
            }
        }

        private static VisualElement BuildPrimitiveInput(
            string type,
            string currentValue,
            IList enumValues,
            string description)
        {
            switch (type)
            {
                case "string":
                    var tf = new TextField { multiline = false, value = currentValue ?? string.Empty };
                    tf.AddToClassList("schema-field-text");
                    if (!string.IsNullOrEmpty(description)) tf.tooltip = description;
                    return tf;

                case "integer":
                    var intF = new IntegerField { value = TryParseInt(currentValue) };
                    intF.AddToClassList("schema-field-integer");
                    return intF;

                case "number":
                    var floatF = new FloatField { value = TryParseFloat(currentValue) };
                    floatF.AddToClassList("schema-field-number");
                    return floatF;

                case "boolean":
                    var toggle = new Toggle { value = currentValue == "true" };
                    toggle.AddToClassList("schema-field-toggle");
                    return toggle;

                default:
                    var fallback = new TextField { multiline = false, value = currentValue ?? string.Empty };
                    fallback.AddToClassList("schema-field-text");
                    fallback.tooltip = $"Type: {type}";
                    return fallback;
            }
        }

        // ── Recursive Value Collection ──

        private string CollectFormValuesAsJson()
        {
            var dict = CollectObjectValues(_schemaFieldsRoot);
            try
            {
                return JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = false });
            }
            catch
            {
                return _currentToolArgsJson ?? "{}";
            }
        }

        private static Dictionary<string, object> CollectObjectValues(VisualElement container)
        {
            var result = new Dictionary<string, object>();
            foreach (var child in container.Children())
            {
                if (!child.ClassListContains("schema-field")) continue;

                var propName = child.userData as string;
                if (string.IsNullOrEmpty(propName)) continue;

                object value = null;

                if (child.ClassListContains("schema-field-primitive"))
                {
                    value = CollectPrimitiveValue(child);
                }
                else if (child.ClassListContains("schema-field-object"))
                {
                    value = CollectNestedObjectValue(child);
                }
                else if (child.ClassListContains("schema-field-array"))
                {
                    value = CollectArrayValue(child);
                }

                if (value != null)
                    result[propName] = value;
            }
            return result;
        }

        private static object CollectNestedObjectValue(VisualElement container)
        {
            var foldout = container.Q<Foldout>();
            if (foldout == null) return null;

            return CollectObjectValues(foldout);
        }

        private static object CollectArrayValue(VisualElement container)
        {
            var listContainer = container.Q<VisualElement>(className: "schema-array-items");
            if (listContainer == null) return null;

            var items = new List<object>();
            foreach (var item in listContainer.Children())
            {
                if (!item.ClassListContains("schema-field-array-item")) continue;

                var row = item.Q<VisualElement>(className: "schema-array-item-row");
                if (row == null) continue;

                // Check if it's an object item (has nested fields)
                var nestedObj = row.Q<VisualElement>(className: "schema-field-object");
                if (nestedObj != null)
                {
                    items.Add(CollectNestedObjectValue(nestedObj));
                }
                else
                {
                    var input = row.Q<VisualElement>(className: "schema-field-input");
                    if (input != null)
                    {
                        var val = ExtractInputValue(input);
                        if (val != null) items.Add(val);
                    }
                }
            }
            return items.Count > 0 ? items : null;
        }

        private static object CollectPrimitiveValue(VisualElement field)
        {
            var input = field.Q<VisualElement>(className: "schema-field-input");
            if (input == null) return null;
            return ExtractInputValue(input);
        }

        private static object ExtractInputValue(VisualElement input)
        {
            return input switch
            {
                TextField tf => tf.value,
                IntegerField intF => intF.value,
                FloatField floatF => (double)floatF.value,
                Toggle toggle => toggle.value,
                DropdownField dropdown => dropdown.value,
                _ => null
            };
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
            _optionsDenyButton.style.display = DisplayStyle.Flex;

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
            _optionsDenyButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(false, "denied");
            };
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
            _inputDenyButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(false, "denied");
            };
        }

        private void HideAllModes()
        {
            _approveButton.style.display = DisplayStyle.None;
            _denyButton.style.display = DisplayStyle.None;
            _optionsContainer.style.display = DisplayStyle.None;
            _optionsDenyButton.style.display = DisplayStyle.None;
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

        private static string GetJsonElementStringValue(JsonElement? element)
        {
            if (element == null) return null;
            var e = element.Value;
            return e.ValueKind switch
            {
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Number => e.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Object => e.GetRawText(),
                JsonValueKind.Array => e.GetRawText(),
                _ => e.GetRawText()
            };
        }

        private static int TryParseInt(string value)
        {
            if (value == null) return 0;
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
            var sb = new System.Text.StringBuilder(camelCase.Length + 2);
            sb.Append(char.ToUpperInvariant(camelCase[0]));
            for (int i = 1; i < camelCase.Length; i++)
            {
                if (char.IsUpper(camelCase[i]))
                    sb.Append(' ');
                sb.Append(camelCase[i]);
            }
            return sb.ToString();
        }
    }
}
