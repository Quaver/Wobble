using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Wobble.Configuration
{
    /// <summary>
    ///     Loads a main YAML document and optionally applies a sparse override. Restricted main documents and
    ///     overrides are immutable by default and opt into external editing with <see cref="ConfigEditableAttribute"/>.
    /// </summary>
    public sealed class YamlConfig<T> where T : class, new()
    {
        private static readonly INamingConvention NamingConvention = PascalCaseNamingConvention.Instance;

        private static readonly object SerializerLock = new object();

        private static readonly object CloneSerializerLock = new object();

        private static readonly object DeserializerLock = new object();

        private static readonly Lazy<ISerializer> SharedSerializer = new Lazy<ISerializer>(() =>
            new SerializerBuilder()
                .WithNamingConvention(NamingConvention)
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults)
                .Build());

        private static readonly Lazy<ISerializer> SharedCloneSerializer = new Lazy<ISerializer>(() =>
            new SerializerBuilder()
                .WithNamingConvention(NamingConvention)
                .WithEventEmitter(next => new QuoteStringsEventEmitter(next))
                .Build());

        private static readonly Lazy<IDeserializer> SharedDeserializer = new Lazy<IDeserializer>(() =>
            new DeserializerBuilder().WithNamingConvention(NamingConvention).Build());

        private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> PropertyMapCache =
            new ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>>();

        private readonly string mainPath;
        private readonly Func<Stream> mainSource;
        private readonly string overridePath;
        private readonly bool optionalMain;
        private readonly bool restrictMainToEditable;

        private static string Serialize(object value)
        {
            lock (SerializerLock)
                return SharedSerializer.Value.Serialize(value);
        }

        private static string SerializeForClone(object value)
        {
            lock (CloneSerializerLock)
                return SharedCloneSerializer.Value.Serialize(value);
        }

        private static object Deserialize(TextReader reader, Type type)
        {
            lock (DeserializerLock)
                return SharedDeserializer.Value.Deserialize(reader, type);
        }

        private static T Deserialize(TextReader reader)
        {
            lock (DeserializerLock)
                return SharedDeserializer.Value.Deserialize<T>(reader);
        }

        private T mainValue;
        private T currentValue;

        /// <summary>
        ///     Warnings produced by the latest load. Invalid player values are ignored.
        /// </summary>
        public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

        private YamlConfig(string mainPath, Func<Stream> mainSource, string overridePath, bool optionalMain = false,
            bool restrictMainToEditable = false)
        {
            if (!optionalMain && string.IsNullOrWhiteSpace(overridePath))
                throw new ArgumentException("A player override path is required.", nameof(overridePath));

            this.mainPath = mainPath;
            this.mainSource = mainSource;
            this.overridePath = overridePath;
            this.optionalMain = optionalMain;
            this.restrictMainToEditable = restrictMainToEditable;

            if (!Reload())
            {
                if (!optionalMain)
                    throw new InvalidDataException(Warnings[0]);

                mainValue = new T();
                currentValue = mainValue;
            }
        }

        /// <summary>
        ///     Loads a filesystem-backed config, creating the main file from model defaults when missing.
        /// </summary>
        public static YamlConfig<T> LoadOrCreate(string mainPath, string overridePath)
        {
            if (string.IsNullOrWhiteSpace(mainPath))
                throw new ArgumentException("A main configuration path is required.", nameof(mainPath));

            if (string.Equals(Path.GetFullPath(mainPath), Path.GetFullPath(overridePath),
                    StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The main and player configuration paths must be different.",
                    nameof(overridePath));

            return new YamlConfig<T>(mainPath, null, overridePath);
        }

        /// <summary>
        ///     Loads a config whose trusted main YAML is supplied by a fresh stream on every reload.
        /// </summary>
        public static YamlConfig<T> Load(Func<Stream> mainSource, string overridePath)
        {
            if (mainSource == null)
                throw new ArgumentNullException(nameof(mainSource));

            return new YamlConfig<T>(null, mainSource, overridePath);
        }

        /// <summary>
        ///     Loads an optional filesystem-backed author configuration without creating a missing file or loading
        ///     an override. Only properties marked <see cref="ConfigEditableAttribute"/> and required document
        ///     metadata are accepted.
        /// </summary>
        public static YamlConfig<T> LoadOptional(string mainPath)
        {
            if (string.IsNullOrWhiteSpace(mainPath))
                throw new ArgumentException("A main configuration path is required.", nameof(mainPath));

            return new YamlConfig<T>(mainPath, null, null, true, true);
        }

        /// <summary>
        ///     Returns the effective configuration instance for read-only consumers without cloning.
        ///     Callers that mutate the configuration must use <see cref="GetSnapshot"/> instead.
        /// </summary>
        public T Current => currentValue;

        /// <summary>
        ///     Returns a detached copy of the effective configuration for reading or editing.
        /// </summary>
        public T GetSnapshot() => Clone(currentValue);

        /// <summary>
        ///     Returns a detached copy of the trusted main configuration.
        /// </summary>
        public T GetMainSnapshot() => Clone(mainValue);

        /// <summary>
        ///     Saves differences for editable properties between an edited model and the main configuration.
        /// </summary>
        public void SaveOverrides(T editedValue)
        {
            if (editedValue == null)
                throw new ArgumentNullException(nameof(editedValue));
            if (string.IsNullOrWhiteSpace(overridePath))
                throw new InvalidOperationException("This configuration does not have a player override file.");

            var overrides = BuildDifferences(typeof(T), mainValue, editedValue, false);
            if (overrides.Children.Count == 0)
            {
                if (File.Exists(overridePath))
                    File.Delete(overridePath);
            }
            else
            {
                using (var writer = new StringWriter())
                {
                    new YamlStream(new YamlDocument(overrides)).Save(writer, false);
                    WriteTextAtomically(overridePath, writer.ToString());
                }
            }

            currentValue = Clone(mainValue);
            ApplyMapping(currentValue, overrides, typeof(T));
        }

        /// <summary>
        ///     Deletes all player overrides and restores the main configuration.
        /// </summary>
        public void ResetOverrides()
        {
            if (string.IsNullOrWhiteSpace(overridePath))
                throw new InvalidOperationException("This configuration does not have a player override file.");

            if (File.Exists(overridePath))
                File.Delete(overridePath);

            currentValue = Clone(mainValue);
        }

        /// <summary>
        ///     Validates and atomically saves a filesystem-backed main configuration.
        /// </summary>
        public bool TrySaveMain(T editedValue, out IReadOnlyList<string> validationErrors)
        {
            var errors = new List<string>();
            if (editedValue == null)
                errors.Add("The main configuration cannot be null.");
            else if (string.IsNullOrWhiteSpace(mainPath) || mainSource != null)
                errors.Add("The main configuration is not filesystem-backed and cannot be saved.");
            else
                ValidateObjectGraph(editedValue, typeof(T), string.Empty, errors);

            if (errors.Count > 0)
            {
                validationErrors = errors.AsReadOnly();
                return false;
            }

            try
            {
                if (restrictMainToEditable)
                {
                    var editable = BuildEditableMapping(typeof(T), editedValue, false);
                    using (var writer = new StringWriter())
                    {
                        new YamlStream(new YamlDocument(editable)).Save(writer, false);
                        WriteTextAtomically(mainPath, writer.ToString());
                    }
                }
                else
                    WriteTextAtomically(mainPath, Serialize(editedValue));

                if (!Reload())
                    errors.AddRange(Warnings);
            }
            catch (Exception e)
            {
                errors.Add("The main YAML configuration could not be saved: " + e.Message);
            }

            validationErrors = errors.AsReadOnly();
            return errors.Count == 0;
        }

        /// <summary>
        ///     Reloads both YAML layers. A bad main document leaves the last valid state in place.
        /// </summary>
        public bool Reload()
        {
            var warnings = new List<string>();
            var loadedMain = new T();

            try
            {
                var contents = ReadMainYaml();
                if (contents == null)
                {
                    mainValue = loadedMain;
                    currentValue = loadedMain;
                    Warnings = warnings.AsReadOnly();
                    return true;
                }

                using (var reader = new StringReader(contents))
                {
                    var yaml = new YamlStream();
                    yaml.Load(reader);
                    if (yaml.Documents.Count != 1 || !(yaml.Documents[0].RootNode is YamlMappingNode root))
                        throw new InvalidDataException("The document must contain one mapping.");

                    if (!ApplyMainMapping(loadedMain, root, typeof(T), string.Empty, warnings, false))
                    {
                        Warnings = warnings.AsReadOnly();
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                warnings.Add("The main YAML configuration could not be loaded: " + e.Message);
                Warnings = warnings.AsReadOnly();
                return false;
            }

            var overrides = LoadPlayerOverrides(warnings);
            if (overrides.Children.Count > 0)
            {
                var loadedCurrent = Clone(loadedMain);
                ApplyMapping(loadedCurrent, overrides, typeof(T));
                currentValue = loadedCurrent;
            }
            else
            {
                currentValue = loadedMain;
            }

            mainValue = loadedMain;
            Warnings = warnings.AsReadOnly();
            return true;
        }

        private string ReadMainYaml()
        {
            if (mainSource != null)
            {
                using (var stream = mainSource())
                {
                    if (stream == null)
                        throw new InvalidOperationException("The main YAML stream factory returned null.");

                    using (var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, false))
                        return reader.ReadToEnd();
                }
            }

            if (!File.Exists(mainPath) && optionalMain)
                return null;

            if (!File.Exists(mainPath))
                WriteTextAtomically(mainPath, Serialize(new T()));

            return File.ReadAllText(mainPath, Encoding.UTF8);
        }

        private YamlMappingNode LoadPlayerOverrides(ICollection<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(overridePath) || !File.Exists(overridePath))
                return new YamlMappingNode();

            try
            {
                using (var reader = File.OpenText(overridePath))
                {
                    var yaml = new YamlStream();
                    yaml.Load(reader);
                    if (yaml.Documents.Count != 1 || !(yaml.Documents[0].RootNode is YamlMappingNode root))
                        throw new InvalidDataException("The document must contain one mapping.");

                    return SanitizeMapping(root, typeof(T), string.Empty, warnings, false);
                }
            }
            catch (Exception e)
            {
                warnings.Add("The player override was ignored: " + e.Message);
                return new YamlMappingNode();
            }
        }

        private bool ApplyMainMapping(object target, YamlMappingNode source, Type modelType, string parentPath,
            ICollection<string> warnings, bool parentIsEditable)
        {
            var properties = GetPropertyMap(modelType);
            var suppliedNames = new HashSet<string>(source.Children.Keys
                .OfType<YamlScalarNode>()
                .Where(x => !string.IsNullOrEmpty(x.Value))
                .Select(x => x.Value), StringComparer.Ordinal);
            var valid = true;

            foreach (var property in properties.Values.Where(x =>
                         x.GetCustomAttribute<ConfigRequiredAttribute>() != null))
            {
                var yamlName = GetYamlName(property);
                if (suppliedNames.Contains(yamlName))
                    continue;

                warnings.Add($"Required main configuration value '{CombinePath(parentPath, yamlName)}' is missing.");
                valid = false;
            }

            foreach (var pair in source.Children)
            {
                if (!(pair.Key is YamlScalarNode key) || string.IsNullOrEmpty(key.Value))
                {
                    warnings.Add("Main configuration keys must be non-empty scalar values.");
                    continue;
                }

                var path = CombinePath(parentPath, key.Value);
                if (!properties.TryGetValue(key.Value, out var property))
                {
                    warnings.Add($"Unknown main configuration value '{path}' was ignored.");
                    continue;
                }

                var required = property.GetCustomAttribute<ConfigRequiredAttribute>() != null;
                var explicitlyEditable = property.GetCustomAttribute<ConfigEditableAttribute>() != null;
                var isEditable = !restrictMainToEditable || parentIsEditable || explicitlyEditable || required;
                try
                {
                    if (pair.Value is YamlMappingNode nested && IsNestedObjectType(property.PropertyType))
                    {
                        var nestedTarget = property.GetValue(target) ?? Activator.CreateInstance(property.PropertyType);
                        if (!ApplyMainMapping(nestedTarget, nested, property.PropertyType, path, warnings,
                                parentIsEditable || explicitlyEditable))
                            valid = false;

                        if (!TryValidatePropertyValue(target, property, nestedTarget, out var validationMessage))
                            throw new ValidationException(validationMessage);

                        property.SetValue(target, nestedTarget);
                        continue;
                    }

                    if (!isEditable)
                    {
                        warnings.Add($"Non-editable main configuration value '{path}' was ignored.");
                        continue;
                    }

                    var value = DeserializeNode(pair.Value, property.PropertyType);
                    if (value == null && IsNonNullableValueType(property.PropertyType))
                        throw new InvalidDataException("A non-nullable value cannot be null.");
                    if (!TryValidatePropertyValue(target, property, value, out var error))
                        throw new ValidationException(error);

                    property.SetValue(target, value);
                }
                catch (Exception e)
                {
                    warnings.Add($"Invalid main configuration value '{path}' was ignored: {e.Message}");
                    if (required)
                        valid = false;
                }
            }

            return valid;
        }

        private YamlMappingNode BuildEditableMapping(Type modelType, object value, bool parentIsEditable)
        {
            var result = new YamlMappingNode();
            foreach (var property in GetPropertyMap(modelType).Values)
            {
                var explicitlyEditable = property.GetCustomAttribute<ConfigEditableAttribute>() != null;
                var required = property.GetCustomAttribute<ConfigRequiredAttribute>() != null;
                var isEditable = parentIsEditable || explicitlyEditable;
                var propertyValue = value == null ? null : property.GetValue(value);

                if (IsNestedObjectType(property.PropertyType) && propertyValue != null)
                {
                    var nested = BuildEditableMapping(property.PropertyType, propertyValue, isEditable);
                    if (nested.Children.Count > 0)
                        result.Add(new YamlScalarNode(GetYamlName(property)), nested);
                }
                else if (isEditable || required)
                    result.Add(new YamlScalarNode(GetYamlName(property)), SerializeToNode(propertyValue));
            }

            return result;
        }

        private YamlMappingNode SanitizeMapping(YamlMappingNode source, Type modelType, string parentPath,
            ICollection<string> warnings, bool parentIsEditable)
        {
            var result = new YamlMappingNode();
            var properties = GetPropertyMap(modelType);

            foreach (var pair in source.Children)
            {
                if (!(pair.Key is YamlScalarNode key) || string.IsNullOrEmpty(key.Value))
                {
                    warnings.Add("Player configuration keys must be non-empty scalar values.");
                    continue;
                }

                var path = CombinePath(parentPath, key.Value);
                if (!properties.TryGetValue(key.Value, out var property))
                {
                    warnings.Add($"Unknown player configuration value '{path}' was ignored.");
                    continue;
                }

                var isEditable = parentIsEditable ||
                                 property.GetCustomAttribute<ConfigEditableAttribute>() != null;

                if (pair.Value is YamlMappingNode nested && IsNestedObjectType(property.PropertyType))
                {
                    var sanitized = SanitizeMapping(nested, property.PropertyType, path, warnings, isEditable);
                    if (sanitized.Children.Count > 0)
                        result.Add(new YamlScalarNode(GetYamlName(property)), sanitized);
                    continue;
                }

                if (!isEditable)
                {
                    warnings.Add($"Non-editable player configuration value '{path}' was ignored.");
                    continue;
                }

                try
                {
                    var value = DeserializeNode(pair.Value, property.PropertyType);
                    if (value == null && IsNonNullableValueType(property.PropertyType))
                        throw new InvalidDataException("A non-nullable value cannot be null.");
                    if (!TryValidatePropertyValue(new object(), property, value, out var validationMessage))
                        throw new ValidationException(validationMessage);

                    result.Add(new YamlScalarNode(GetYamlName(property)), pair.Value);
                }
                catch (Exception e)
                {
                    warnings.Add($"Invalid player configuration value '{path}' was ignored: {e.Message}");
                }
            }

            return result;
        }

        private static bool TryValidatePropertyValue(object target, PropertyInfo property, object value,
            out string message)
        {
            var results = new List<ValidationResult>();
            var context = new ValidationContext(target ?? new object()) { MemberName = property.Name };
            if (Validator.TryValidateValue(value, context, results,
                    property.GetCustomAttributes<ValidationAttribute>(true)))
            {
                message = null;
                return true;
            }

            message = string.Join("; ", results.Select(x => x.ErrorMessage));
            return false;
        }

        private void ValidateObjectGraph(object value, Type modelType, string parentPath,
            ICollection<string> errors)
        {
            if (value == null)
            {
                errors.Add($"Configuration value '{parentPath}' cannot be null.");
                return;
            }

            foreach (var property in GetPropertyMap(modelType).Values)
            {
                var yamlName = GetYamlName(property);
                var path = CombinePath(parentPath, yamlName);
                var propertyValue = property.GetValue(value);
                if (!TryValidatePropertyValue(value, property, propertyValue, out var message))
                    errors.Add($"Invalid configuration value '{path}': {message}");

                if (propertyValue != null && IsNestedObjectType(property.PropertyType))
                    ValidateObjectGraph(propertyValue, property.PropertyType, path, errors);
            }
        }

        private void ApplyMapping(object target, YamlMappingNode mapping, Type modelType)
        {
            var properties = GetPropertyMap(modelType);
            foreach (var pair in mapping.Children)
            {
                var property = properties[((YamlScalarNode) pair.Key).Value];
                if (pair.Value is YamlMappingNode nested && IsNestedObjectType(property.PropertyType))
                {
                    var nestedTarget = property.GetValue(target) ?? Activator.CreateInstance(property.PropertyType);
                    property.SetValue(target, nestedTarget);
                    ApplyMapping(nestedTarget, nested, property.PropertyType);
                }
                else
                    property.SetValue(target, DeserializeNode(pair.Value, property.PropertyType));
            }
        }

        private YamlMappingNode BuildDifferences(Type modelType, object main, object edited,
            bool parentIsEditable)
        {
            var result = new YamlMappingNode();
            foreach (var pair in GetPropertyMap(modelType))
            {
                var property = pair.Value;
                var isEditable = parentIsEditable ||
                                 property.GetCustomAttribute<ConfigEditableAttribute>() != null;

                var mainProperty = main == null ? null : property.GetValue(main);
                var editedProperty = edited == null ? null : property.GetValue(edited);

                if (IsNestedObjectType(property.PropertyType) && mainProperty != null && editedProperty != null)
                {
                    var nested = BuildDifferences(property.PropertyType, mainProperty, editedProperty, isEditable);
                    if (nested.Children.Count > 0)
                        result.Add(new YamlScalarNode(pair.Key), nested);
                }
                else if (isEditable && !ValuesEqual(mainProperty, editedProperty))
                    result.Add(new YamlScalarNode(pair.Key), SerializeToNode(editedProperty));
            }

            return result;
        }

        private static Dictionary<string, PropertyInfo> GetPropertyMap(Type type) =>
            PropertyMapCache.GetOrAdd(type, t =>
            {
                var result = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
                foreach (var property in t.GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (property.GetMethod == null || !property.GetMethod.IsPublic || property.SetMethod == null ||
                        !property.SetMethod.IsPublic || property.GetIndexParameters().Length != 0 ||
                        property.GetCustomAttribute<YamlIgnoreAttribute>() != null)
                        continue;

                    result.Add(GetYamlName(property), property);
                }

                return result;
            });

        private static string GetYamlName(PropertyInfo property)
        {
            var member = property.GetCustomAttribute<YamlMemberAttribute>();
            return member != null && !string.IsNullOrEmpty(member.Alias)
                ? member.Alias
                : NamingConvention.Apply(property.Name);
        }

        private static bool IsNestedObjectType(Type type) =>
            type.IsClass && type != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(type);

        private static bool IsNonNullableValueType(Type type) =>
            type.IsValueType && Nullable.GetUnderlyingType(type) == null;

        private static string CombinePath(string parent, string name) =>
            string.IsNullOrEmpty(parent) ? name : parent + "." + name;

        private static object DeserializeNode(YamlNode node, Type type)
        {
            if (node is YamlScalarNode scalar && TryDeserializeScalar(scalar, type, out var scalarValue))
                return scalarValue;

            using (var writer = new StringWriter())
            {
                new YamlStream(new YamlDocument(node)).Save(writer, false);
                using (var reader = new StringReader(writer.ToString()))
                    return Deserialize(reader, type);
            }
        }

        private static bool TryDeserializeScalar(YamlScalarNode scalar, Type type, out object result)
        {
            if (!scalar.Tag.IsEmpty)
            {
                result = null;
                return false;
            }

            var raw = scalar.Value;
            if (scalar.Style == YamlDotNet.Core.ScalarStyle.Plain && string.IsNullOrEmpty(raw))
            {
                result = null;
                return false;
            }

            var isPlainNull = scalar.Style == YamlDotNet.Core.ScalarStyle.Plain &&
                              (raw == "~" || raw == "null" || raw == "Null" || raw == "NULL");

            var nullableUnderlying = Nullable.GetUnderlyingType(type);
            var targetType = nullableUnderlying ?? type;

            if (isPlainNull)
            {
                if (!type.IsValueType || nullableUnderlying != null)
                {
                    result = null;
                    return true;
                }

                result = null;
                return false;
            }

            if (targetType == typeof(string))
            {
                result = raw ?? string.Empty;
                return true;
            }

            if (string.IsNullOrEmpty(raw))
            {
                result = null;
                return false;
            }

            if (targetType.IsEnum)
            {
                if (char.IsLetter(raw[0]) && Enum.TryParse(targetType, raw, true, out var enumVal))
                {
                    result = enumVal;
                    return true;
                }

                result = null;
                return false;
            }

            switch (Type.GetTypeCode(targetType))
            {
                case TypeCode.Boolean:
                    if (raw == "true" || raw == "True" || raw == "TRUE")
                    {
                        result = true;
                        return true;
                    }

                    if (raw == "false" || raw == "False" || raw == "FALSE")
                    {
                        result = false;
                        return true;
                    }

                    break;

                case TypeCode.Int32:
                    if (IsUnambiguousDecimalInteger(raw, true) &&
                        int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var intVal))
                    {
                        result = intVal;
                        return true;
                    }

                    break;

                case TypeCode.Int64:
                    if (IsUnambiguousDecimalInteger(raw, true) &&
                        long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var longVal) &&
                        longVal != long.MinValue)
                    {
                        result = longVal;
                        return true;
                    }

                    break;

                case TypeCode.Byte:
                    if (IsUnambiguousDecimalInteger(raw, false) &&
                        byte.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var byteVal))
                    {
                        result = byteVal;
                        return true;
                    }

                    break;

                case TypeCode.Single:
                    if (IsUnambiguousDecimalFloat(raw) &&
                        float.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                            CultureInfo.InvariantCulture, out var floatVal))
                    {
                        result = floatVal;
                        return true;
                    }

                    break;

                case TypeCode.Double:
                    if (IsUnambiguousDecimalFloat(raw) &&
                        double.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                            CultureInfo.InvariantCulture, out var doubleVal))
                    {
                        result = doubleVal;
                        return true;
                    }

                    break;
            }

            result = null;
            return false;
        }

        private static bool IsUnambiguousDecimalInteger(string raw, bool allowSign)
        {
            var start = 0;
            if (allowSign && (raw[0] == '-' || raw[0] == '+'))
                start = 1;

            var digitCount = raw.Length - start;
            if (digitCount <= 0)
                return false;

            if (digitCount > 1 && raw[start] == '0')
                return false;

            for (var i = start; i < raw.Length; i++)
            {
                if (raw[i] < '0' || raw[i] > '9')
                    return false;
            }

            return true;
        }

        private static bool IsUnambiguousDecimalFloat(string raw)
        {
            var i = 0;
            if (raw[0] == '-' || raw[0] == '+')
                i = 1;

            var intStart = i;
            while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
                i++;

            var intDigits = i - intStart;
            if (intDigits > 1 && raw[intStart] == '0')
                return false;

            var fracDigits = 0;
            if (i < raw.Length && raw[i] == '.')
            {
                i++;
                var fracStart = i;
                while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
                    i++;

                fracDigits = i - fracStart;
            }

            if (intDigits == 0 && fracDigits == 0)
                return false;

            if (i < raw.Length && (raw[i] == 'e' || raw[i] == 'E'))
            {
                i++;
                if (i < raw.Length && (raw[i] == '+' || raw[i] == '-'))
                    i++;

                var expStart = i;
                while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
                    i++;

                if (i == expStart)
                    return false;
            }

            return i == raw.Length;
        }

        private static YamlNode SerializeToNode(object value)
        {
            using (var reader = new StringReader(Serialize(value)))
            {
                var yaml = new YamlStream();
                yaml.Load(reader);
                return yaml.Documents[0].RootNode;
            }
        }

        private static T Clone(T value)
        {
            using (var reader = new StringReader(SerializeForClone(value)))
                return Deserialize(reader);
        }

        private static bool ValuesEqual(object left, object right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null)
                return false;
            if (left.GetType().IsValueType || left is string)
                return left.Equals(right);

            return Serialize(left) == Serialize(right);
        }

        private static void WriteTextAtomically(string path, string contents)
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporaryPath, contents, Encoding.UTF8);
                File.Move(temporaryPath, fullPath, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        private sealed class QuoteStringsEventEmitter : YamlDotNet.Serialization.EventEmitters.ChainedEventEmitter
        {
            public QuoteStringsEventEmitter(IEventEmitter nextEmitter) : base(nextEmitter)
            {
            }

            public override void Emit(ScalarEventInfo eventInfo, YamlDotNet.Core.IEmitter emitter)
            {
                if (eventInfo.Source.Value is string)
                    eventInfo.Style = YamlDotNet.Core.ScalarStyle.DoubleQuoted;

                base.Emit(eventInfo, emitter);
            }
        }
    }
}
